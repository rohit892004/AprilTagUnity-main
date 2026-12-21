// Rename this file to EnemyAI.cs when importing into Unity (the file name must match the EnemyAI class name).
using UnityEngine;
using UnityEngine.Events;

/// <summary>Anything that can receive damage. EnemyAI implements it; the player should too.</summary>
public interface IDamageable
{
    /// <summary>Applies <paramref name="amount"/> damage caused by <paramref name="source"/> (may be null).</summary>
    void TakeDamage(float amount, GameObject source);
}

/// <summary>States of the EnemyAI state machine. Dead is terminal.</summary>
public enum EnemyState
{
    /// <summary>Standing still or wandering near the spawn point.</summary>
    Idle,
    /// <summary>Moving toward the target.</summary>
    Chase,
    /// <summary>Holding position during the attack wind-up.</summary>
    Attack,
    /// <summary>Terminal. No movement, turning, attacks or cooldown.</summary>
    Dead
}

/// <summary>
/// The plane the enemy moves and measures on. (The GDD calls this enum "Plane"; it is named
/// EnemyPlane here because "Plane" would clash with UnityEngine.Plane.)
/// </summary>
public enum EnemyPlane
{
    /// <summary>3D. Maths ignores Y; the enemy turns around world Y so transform.forward faces the target.</summary>
    XZ_3D,
    /// <summary>2D. Maths ignores Z; the enemy turns around Z so transform.right faces the target (or flips localScale.x).</summary>
    XY_2D
}

/// <summary>What the enemy does in Idle.</summary>
public enum IdleBehavior
{
    /// <summary>Does not move.</summary>
    StandStill,
    /// <summary>Walks to random points within Wander Radius of the spawn point, pausing between them.</summary>
    Wander
}

/// <summary>
/// "Chaser" enemy from the Enemy AI GDD: notices the player, closes the distance on a straight line and
/// makes a telegraphed melee attack. Works in 3D (XZ) or 2D (XY), with a Rigidbody, a Rigidbody2D or neither.
/// All presentation hooks are exposed as UnityEvents (Inspector) and matching C# events (code).
/// </summary>
[DisallowMultipleComponent]
public class EnemyAI : MonoBehaviour, IDamageable
{
    // ------------------------------------------------------------------ UnityEvent types

    /// <summary>UnityEvent with a Transform payload.</summary>
    [System.Serializable] public class TransformEvent : UnityEvent<Transform> { }
    /// <summary>UnityEvent with (from, to) state payload.</summary>
    [System.Serializable] public class StateChangedEvent : UnityEvent<EnemyState, EnemyState> { }
    /// <summary>UnityEvent with a float payload.</summary>
    [System.Serializable] public class FloatEvent : UnityEvent<float> { }
    /// <summary>UnityEvent with (target, damage) payload.</summary>
    [System.Serializable] public class AttackHitEvent : UnityEvent<Transform, float> { }
    /// <summary>UnityEvent with (amount, currentHealth) payload.</summary>
    [System.Serializable] public class DamagedEvent : UnityEvent<float, float> { }

    private enum MotionMode { Transform, Rigidbody3D, Rigidbody2D }
    private enum Goal { None, Target, WanderPoint }

    private const float WanderArriveDistance = 0.1f;
    private const float StoppingDistanceMargin = 0.05f;
    private const float MinFacingSqr = 0.0001f;
    private const float FlipDeadZone = 0.01f;
    private const int MaxLineOfSightHits = 8;

    // ------------------------------------------------------------------ Inspector

    [Header("Target")]
    [Tooltip("Explicit target. Takes priority over the tag search. Leave empty to find the GameObject tagged Player Tag.")]
    [SerializeField] private Transform target;
    [Tooltip("Tag searched for when no usable Target is assigned.")]
    [SerializeField] private string playerTag = "Player";
    [Tooltip("Seconds between tag searches while no target is known (never searched every frame).")]
    [SerializeField, Min(0.1f)] private float targetSearchInterval = 1f;

    [Header("Plane & Facing")]
    [Tooltip("XZ_3D: maths ignores Y, faces with transform.forward. XY_2D: maths ignores Z, faces with transform.right.")]
    [SerializeField] private EnemyPlane plane = EnemyPlane.XZ_3D;
    [Tooltip("XY_2D only: flip localScale.x (art must face +X) instead of rotating around Z.")]
    [SerializeField] private bool flipSpriteInsteadOfRotating = true;
    [Tooltip("Degrees per second. Applies in every state except Dead.")]
    [SerializeField, Min(0f)] private float turnSpeed = 360f;

    [Header("Health")]
    [Tooltip("Starting and maximum health. The enemy dies at <= 0.")]
    [SerializeField, Min(1f)] private float maxHealth = 100f;
    [Tooltip("Seconds before the GameObject is destroyed after death. 0 = never destroy.")]
    [SerializeField, Min(0f)] private float corpseDuration = 3f;

    [Header("Detection")]
    [Tooltip("Planar distance at which Idle -> Chase.")]
    [SerializeField, Min(0f)] private float detectionRange = 8f;
    [Tooltip("Planar distance beyond which Chase -> Idle. Clamped to >= Detection Range + 1 (hysteresis).")]
    [SerializeField, Min(1f)] private float loseSightRange = 12f;
    [Tooltip("Not in the GDD stat table. After damage-aggro from Idle, the Lose-Sight Range check is suspended for up to this many seconds " +
             "(or until the target comes inside Lose-Sight Range), so a long-range hit does not cause an instant Chase -> Idle flicker.")]
    [SerializeField, Min(0f)] private float damageAggroDuration = 3f;

    [Header("Line Of Sight")]
    [Tooltip("When ON, detection, attacking and hits need a clear line from the eye point to the target.")]
    [SerializeField] private bool requireLineOfSight = false;
    [Tooltip("Layers that block line of sight. The enemy's own colliders and the target's colliders are always ignored.")]
    [SerializeField] private LayerMask obstacleLayers = 1; // Default layer
    [Tooltip("Optional ray origin (e.g. the head). Empty = this transform's position.")]
    [SerializeField] private Transform eyePoint;
    [Tooltip("Seconds between line-of-sight casts.")]
    [SerializeField, Min(0.02f)] private float lineOfSightCheckInterval = 0.2f;
    [Tooltip("Chase gives up after line of sight has been blocked continuously for longer than this (seconds).")]
    [SerializeField, Min(0f)] private float losGraceTime = 2f;

    [Header("Movement")]
    [Tooltip("Chase speed in units/second (player walk is assumed ~4 u/s, so the player can escape).")]
    [SerializeField, Min(0f)] private float moveSpeed = 3.5f;
    [Tooltip("The enemy stops and holds at this planar distance. Clamped to below Attack Range.")]
    [SerializeField, Min(0f)] private float stoppingDistance = 1.2f;

    [Header("Attack")]
    [Tooltip("Planar distance checked when the attack starts and again when the wind-up ends.")]
    [SerializeField, Min(0f)] private float attackRange = 1.5f;
    [Tooltip("Damage delivered through IDamageable.TakeDamage on the target (or its parents).")]
    [SerializeField, Min(0f)] private float attackDamage = 10f;
    [Tooltip("Seconds. Starts when an attack resolves, hit or miss. Ticks in every state except Dead.")]
    [SerializeField, Min(0f)] private float attackCooldown = 1.5f;
    [Tooltip("Telegraph seconds. The enemy cannot move during it but keeps turning.")]
    [SerializeField, Min(0f)] private float attackWindup = 0.5f;

    [Header("Idle")]
    [Tooltip("StandStill or Wander.")]
    [SerializeField] private IdleBehavior idleBehavior = IdleBehavior.StandStill;
    [Tooltip("Wander only: random point within this radius of the spawn point.")]
    [SerializeField, Min(0f)] private float wanderRadius = 3f;
    [Tooltip("Wander only: units/second.")]
    [SerializeField, Min(0f)] private float wanderSpeed = 1.5f;
    [Tooltip("Wander only: minimum random pause (seconds) after reaching each wander point.")]
    [SerializeField, Min(0f)] private float wanderPauseMin = 2f;
    [Tooltip("Wander only: maximum random pause (seconds). Clamped to >= Wander Pause Min.")]
    [SerializeField, Min(0f)] private float wanderPauseMax = 4f;

    [Header("Events")]
    [Tooltip("Idle -> Chase. Payload: target.")]
    [SerializeField] private TransformEvent onDetected = new TransformEvent();
    [Tooltip("Chase/Attack -> Idle because the target was lost.")]
    [SerializeField] private UnityEvent onLostTarget = new UnityEvent();
    [Tooltip("Any state change. Payload: from, to.")]
    [SerializeField] private StateChangedEvent onStateChanged = new StateChangedEvent();
    [Tooltip("Attack wind-up starts. Payload: wind-up seconds.")]
    [SerializeField] private FloatEvent onAttackWindup = new FloatEvent();
    [Tooltip("A resolved attack hits. Payload: target, damage.")]
    [SerializeField] private AttackHitEvent onAttackHit = new AttackHitEvent();
    [Tooltip("A resolved attack misses.")]
    [SerializeField] private UnityEvent onAttackMissed = new UnityEvent();
    [Tooltip("The enemy takes damage (not when Dead). Payload: amount, current health.")]
    [SerializeField] private DamagedEvent onDamaged = new DamagedEvent();
    [Tooltip("Health reached <= 0. Fires exactly once.")]
    [SerializeField] private UnityEvent onDeath = new UnityEvent();

    // ------------------------------------------------------------------ C# events

    /// <summary>Idle -> Chase (detection or damage-aggro). Payload: target.</summary>
    public event System.Action<Transform> OnDetected;
    /// <summary>Chase/Attack -> Idle because the target was lost (out of range, LOS grace expired, destroyed or inactive).</summary>
    public event System.Action OnLostTarget;
    /// <summary>Any state change. Payload: from, to.</summary>
    public event System.Action<EnemyState, EnemyState> OnStateChanged;
    /// <summary>Attack wind-up starts. Payload: wind-up seconds.</summary>
    public event System.Action<float> OnAttackWindup;
    /// <summary>A resolved attack hits. Payload: target, damage.</summary>
    public event System.Action<Transform, float> OnAttackHit;
    /// <summary>A resolved attack misses.</summary>
    public event System.Action OnAttackMissed;
    /// <summary>The enemy takes damage (not when Dead). Payload: amount, current health after the hit.</summary>
    public event System.Action<float, float> OnDamaged;
    /// <summary>Health reached &lt;= 0. Fires exactly once.</summary>
    public event System.Action OnDeath;

    // ------------------------------------------------------------------ Public read-only API

    /// <summary>Current state-machine state.</summary>
    public EnemyState CurrentState => currentState;
    /// <summary>Current health (never below 0).</summary>
    public float CurrentHealth => currentHealth;
    /// <summary>Maximum health.</summary>
    public float MaxHealth => maxHealth;
    /// <summary>Seconds until the next attack may start (0 = ready).</summary>
    public float CooldownRemaining => cooldownRemaining;
    /// <summary>Seconds left in the current wind-up (0 when not attacking).</summary>
    public float WindupRemaining => windupRemaining;
    /// <summary>Current usable target, or null if none is known.</summary>
    public Transform Target => HasUsableTarget ? currentTarget : null;
    /// <summary>True once the enemy has died.</summary>
    public bool IsDead => currentState == EnemyState.Dead;
    /// <summary>Cached line-of-sight result (always true when line of sight is not required).</summary>
    public bool HasLineOfSight => LineOfSightOk;
    /// <summary>The plane the enemy works on.</summary>
    public EnemyPlane ActivePlane => plane;
    /// <summary>Attack range in units.</summary>
    public float AttackRange => attackRange;
    /// <summary>Source GameObject of the most recent damage (may be null).</summary>
    public GameObject LastDamageSource => lastDamageSource;

    /// <summary>Detection range. Setting it also raises Lose-Sight Range to at least Detection Range + 1.</summary>
    public float DetectionRange
    {
        get => detectionRange;
        set
        {
            detectionRange = Mathf.Max(0f, value);
            loseSightRange = Mathf.Max(loseSightRange, detectionRange + 1f);
        }
    }

    /// <summary>Lose-sight range. The setter clamps it to at least Detection Range + 1.</summary>
    public float LoseSightRange
    {
        get => loseSightRange;
        set => loseSightRange = Mathf.Max(value, detectionRange + 1f);
    }

    // ------------------------------------------------------------------ Runtime state

    private EnemyState currentState = EnemyState.Idle;
    private float currentHealth;
    private float cooldownRemaining;
    private float windupRemaining;
    private float aggroTimer;
    private GameObject lastDamageSource;

    private Transform currentTarget;
    private bool hasTarget;            // tracked separately so a destroyed target is detected (Unity null)
    private float searchTimer;
    private bool tagSearchFailed;

    private bool hasLineOfSight = true;
    private float losCheckTimer;
    private float losBlockedTime;

    private Vector3 spawnPosition;
    private Vector3 wanderPoint;
    private bool wanderWalking;
    private float wanderTimer;

    private Goal moveGoal = Goal.None;
    private Goal faceGoal = Goal.None;

    private MotionMode motionMode = MotionMode.Transform;
    private Rigidbody body3D;
    private Rigidbody2D body2D;
    private bool initialized;
    private bool started;

    private readonly RaycastHit[] losHits3D = new RaycastHit[MaxLineOfSightHits];
    private readonly RaycastHit2D[] losHits2D = new RaycastHit2D[MaxLineOfSightHits];
    private ContactFilter2D losFilter2D;

    private bool HasUsableTarget => hasTarget && IsUsable(currentTarget);
    private bool LineOfSightOk => !requireLineOfSight || hasLineOfSight;
    private Vector3 EyePosition => eyePoint != null ? eyePoint.position : transform.position;

    // ------------------------------------------------------------------ Unity messages

    private void Awake()
    {
        currentHealth = maxHealth;
        ResolveMotionMode();
        initialized = true;
    }

    private void Start()
    {
        spawnPosition = transform.position;
        started = true;
        if (currentState == EnemyState.Dead) return;

        AcquireTarget();
        searchTimer = targetSearchInterval;
        if (currentState == EnemyState.Idle) EnterIdle(); // initial entry; not a "change", so OnStateChanged is not fired
    }

    private void Update()
    {
        if (currentState == EnemyState.Dead) return;
        float dt = Time.deltaTime;

        // Cooldown ticks in every state except Dead and is never reset by state changes.
        if (cooldownRemaining > 0f) cooldownRemaining = Mathf.Max(0f, cooldownRemaining - dt);

        UpdateTargetAcquisition(dt);
        UpdateLineOfSight(dt);

        switch (currentState)
        {
            case EnemyState.Idle: UpdateIdle(dt); break;
            case EnemyState.Chase: UpdateChase(dt); break;
            case EnemyState.Attack: UpdateAttack(dt); break;
        }

        if (motionMode == MotionMode.Transform) StepMotion(dt);
    }

    private void FixedUpdate()
    {
        if (motionMode != MotionMode.Transform) StepMotion(Time.fixedDeltaTime);
    }

    private void OnDisable()
    {
        // Disabling mid wind-up cancels the attack: no damage, no hit/miss event, no cooldown.
        if (currentState == EnemyState.Attack) ChangeState(EnemyState.Chase);
    }

    private void OnValidate()
    {
        loseSightRange = Mathf.Max(loseSightRange, detectionRange + 1f);
        stoppingDistance = Mathf.Clamp(stoppingDistance, 0f, Mathf.Max(0f, attackRange - StoppingDistanceMargin));
        wanderPauseMax = Mathf.Max(wanderPauseMax, wanderPauseMin);

        if (Application.isPlaying && initialized)
        {
            currentHealth = Mathf.Min(currentHealth, maxHealth);
            ResolveMotionMode();
        }
    }

    // ------------------------------------------------------------------ Damage (IDamageable)

    /// <summary>
    /// Applies damage. Ignored when Dead or when amount &lt;= 0. Fires OnDamaged, then dies at health &lt;= 0;
    /// otherwise, if Idle with a known target, aggroes into Chase regardless of range.
    /// </summary>
    public void TakeDamage(float amount, GameObject source)
    {
        // !(amount > 0f) also rejects NaN, which would otherwise make health NaN and the enemy unkillable (QA CR-07).
        if (currentState == EnemyState.Dead || !(amount > 0f)) return;

        lastDamageSource = source;
        currentHealth = Mathf.Max(0f, currentHealth - amount);

        // try/finally: a throwing OnDamaged listener must not stop a lethal hit from killing (QA CR-02).
        try
        {
            onDamaged?.Invoke(amount, currentHealth);
            OnDamaged?.Invoke(amount, currentHealth);
        }
        finally
        {
            // A listener may already have dealt more (lethal) damage, so re-check the state.
            if (currentState != EnemyState.Dead)
            {
                if (currentHealth <= 0f)
                {
                    ChangeState(EnemyState.Dead);
                }
                else if (currentState == EnemyState.Idle && HasUsableTarget)
                {
                    aggroTimer = damageAggroDuration;
                    ChangeState(EnemyState.Chase);
                }
            }
        }
    }

    /// <summary>
    /// Assigns an explicit target (takes priority over the tag search). Passing null or an inactive
    /// transform drops the current target; the tag search then resumes.
    /// </summary>
    public void SetTarget(Transform newTarget)
    {
        target = newTarget;
        if (currentState == EnemyState.Dead) return;

        if (IsUsable(newTarget)) SetCurrentTarget(newTarget);
        else if (hasTarget) LoseTarget();
    }

    // ------------------------------------------------------------------ State machine

    private void ChangeState(EnemyState next)
    {
        if (next == currentState || currentState == EnemyState.Dead) return;

        EnemyState previous = currentState;
        ExitState(previous);
        currentState = next;
        EnterState(next, previous);

        // try/finally: a throwing OnStateChanged listener must not swallow the state-specific event,
        // e.g. OnDeath (QA CR-02).
        try
        {
            onStateChanged?.Invoke(previous, next);
            OnStateChanged?.Invoke(previous, next);
        }
        finally
        {
            if (currentState == next) FireStateEvent(previous, next); // skip if a listener already moved the machine on
        }
    }

    private void FireStateEvent(EnemyState previous, EnemyState next)
    {
        switch (next)
        {
            case EnemyState.Chase:
                if (previous == EnemyState.Idle)
                {
                    onDetected?.Invoke(currentTarget);
                    OnDetected?.Invoke(currentTarget);
                }
                break;
            case EnemyState.Idle:
                if (previous == EnemyState.Chase || previous == EnemyState.Attack)
                {
                    onLostTarget?.Invoke();
                    OnLostTarget?.Invoke();
                }
                break;
            case EnemyState.Attack:
                onAttackWindup?.Invoke(attackWindup);
                OnAttackWindup?.Invoke(attackWindup);
                break;
            case EnemyState.Dead:
                onDeath?.Invoke();
                OnDeath?.Invoke();
                break;
        }
    }

    private void EnterState(EnemyState state, EnemyState previous)
    {
        switch (state)
        {
            case EnemyState.Idle: EnterIdle(); break;
            case EnemyState.Chase: EnterChase(previous); break;
            case EnemyState.Attack: EnterAttack(); break;
            case EnemyState.Dead: EnterDead(); break;
        }
    }

    private void ExitState(EnemyState state)
    {
        switch (state)
        {
            case EnemyState.Idle: wanderWalking = false; break;
            case EnemyState.Chase: break;
            case EnemyState.Attack: windupRemaining = 0f; break; // cancels an unresolved wind-up
        }
    }

    // ---- Idle

    private void EnterIdle()
    {
        moveGoal = Goal.None;
        faceGoal = Goal.None;
        aggroTimer = 0f;
        if (idleBehavior == IdleBehavior.Wander) BeginWanderPause();
    }

    private void UpdateIdle(float dt)
    {
        if (HasUsableTarget && PlanarSqrDistanceToTarget() <= detectionRange * detectionRange && LineOfSightOk)
        {
            ChangeState(EnemyState.Chase);
            return;
        }

        if (idleBehavior != IdleBehavior.Wander)
        {
            moveGoal = Goal.None;
            faceGoal = Goal.None;
            return;
        }

        wanderTimer -= dt;
        if (wanderWalking)
        {
            bool arrived = Flatten(wanderPoint - transform.position).sqrMagnitude <= WanderArriveDistance * WanderArriveDistance;
            if (arrived || wanderTimer <= 0f) BeginWanderPause(); // timer = stuck guard
        }
        else if (wanderTimer <= 0f)
        {
            BeginWanderLeg();
        }
    }

    private void BeginWanderPause()
    {
        wanderWalking = false;
        wanderTimer = Random.Range(wanderPauseMin, wanderPauseMax);
        moveGoal = Goal.None;
        faceGoal = Goal.None;
    }

    private void BeginWanderLeg()
    {
        Vector2 offset = Random.insideUnitCircle * wanderRadius;
        wanderPoint = spawnPosition + PlanarVector(offset.x, offset.y);
        wanderWalking = true;
        wanderTimer = (2f * wanderRadius) / Mathf.Max(0.01f, wanderSpeed) + 1f; // give up on unreachable points
        moveGoal = Goal.WanderPoint;
        faceGoal = Goal.WanderPoint;
    }

    // ---- Chase

    private void EnterChase(EnemyState previous)
    {
        if (previous == EnemyState.Idle) losBlockedTime = 0f;
        moveGoal = Goal.Target;
        faceGoal = Goal.Target;
    }

    private void UpdateChase(float dt)
    {
        if (!HasUsableTarget)
        {
            ChangeState(EnemyState.Idle);
            return;
        }

        float sqrDistance = PlanarSqrDistanceToTarget();
        float loseSqr = loseSightRange * loseSightRange;

        if (aggroTimer > 0f) aggroTimer = sqrDistance <= loseSqr ? 0f : aggroTimer - dt;

        if (aggroTimer <= 0f && sqrDistance > loseSqr)
        {
            ChangeState(EnemyState.Idle);
            return;
        }

        if (requireLineOfSight && losBlockedTime > losGraceTime)
        {
            ChangeState(EnemyState.Idle);
            return;
        }

        if (sqrDistance <= attackRange * attackRange && cooldownRemaining <= 0f && LineOfSightOk)
        {
            ChangeState(EnemyState.Attack);
            return;
        }

        moveGoal = Goal.Target;
        faceGoal = Goal.Target;
    }

    // ---- Attack

    private void EnterAttack()
    {
        windupRemaining = attackWindup;
        moveGoal = Goal.None;     // cannot move during the wind-up...
        faceGoal = Goal.Target;   // ...but keeps turning
    }

    private void UpdateAttack(float dt)
    {
        if (!HasUsableTarget)
        {
            ChangeState(EnemyState.Idle); // no resolution, no cooldown
            return;
        }

        windupRemaining -= dt;
        if (windupRemaining > 0f) return;

        ResolveAttack();
    }

    /// <summary>Single resolution at wind-up end: hit only if still in range and (if required) in line of sight.</summary>
    private void ResolveAttack()
    {
        Transform victim = currentTarget;
        bool inRange = PlanarSqrDistanceToTarget() <= attackRange * attackRange;

        if (requireLineOfSight)
        {
            hasLineOfSight = CheckLineOfSight(); // fresh cast, not the cached value
            losCheckTimer = lineOfSightCheckInterval;
        }

        bool hit = inRange && LineOfSightOk;
        windupRemaining = 0f;
        cooldownRemaining = attackCooldown; // starts on hit or miss

        // try/finally: if the victim's TakeDamage or any hit/miss listener throws, the enemy must still
        // leave Attack. Otherwise it would re-resolve every frame with no telegraph or cooldown (QA CR-01).
        try
        {
            if (hit)
            {
                IDamageable damageable = victim.GetComponentInParent<IDamageable>();
                if (damageable != null && !ReferenceEquals(damageable, this))
                    damageable.TakeDamage(attackDamage, gameObject);

                onAttackHit?.Invoke(victim, attackDamage);
                OnAttackHit?.Invoke(victim, attackDamage);
            }
            else
            {
                onAttackMissed?.Invoke();
                OnAttackMissed?.Invoke();
            }
        }
        finally
        {
            if (currentState == EnemyState.Attack) ChangeState(EnemyState.Chase);
        }
    }

    // ---- Dead

    private void EnterDead()
    {
        moveGoal = Goal.None;
        faceGoal = Goal.None;
        windupRemaining = 0f;
        aggroTimer = 0f;

        // One-off allocations at death are fine.
        Collider[] colliders3D = GetComponentsInChildren<Collider>();
        for (int i = 0; i < colliders3D.Length; i++) colliders3D[i].enabled = false;

        Collider2D[] colliders2D = GetComponentsInChildren<Collider2D>();
        for (int i = 0; i < colliders2D.Length; i++) colliders2D[i].enabled = false;

        // Stop the body so it does not fall through the world once its colliders are off.
        if (body3D != null)
        {
            if (body3D.collisionDetectionMode == CollisionDetectionMode.Continuous ||
                body3D.collisionDetectionMode == CollisionDetectionMode.ContinuousDynamic)
                body3D.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative; // valid for kinematic
            body3D.isKinematic = true;
        }
        if (body2D != null) body2D.simulated = false;

        if (corpseDuration > 0f) Destroy(gameObject, corpseDuration);
    }

    // ------------------------------------------------------------------ Target acquisition

    private void UpdateTargetAcquisition(float dt)
    {
        if (hasTarget && !IsUsable(currentTarget)) LoseTarget(); // destroyed or deactivated
        if (hasTarget) return;

        searchTimer -= dt;
        if (searchTimer > 0f) return;
        searchTimer = targetSearchInterval;
        AcquireTarget();
    }

    private void AcquireTarget()
    {
        if (IsUsable(target))
        {
            SetCurrentTarget(target);
            return;
        }

        if (tagSearchFailed || string.IsNullOrEmpty(playerTag)) return;

        GameObject found;
        try
        {
            found = GameObject.FindWithTag(playerTag);
        }
        catch (UnityException)
        {
            tagSearchFailed = true; // tag not defined in the Tag Manager; stop retrying
            Debug.LogError($"{name}: tag '{playerTag}' is not defined. EnemyAI will not search by tag.", this);
            return;
        }

        if (found != null) SetCurrentTarget(found.transform);
    }

    private void SetCurrentTarget(Transform newTarget)
    {
        if (hasTarget && currentTarget == newTarget) return;

        currentTarget = newTarget;
        hasTarget = true;
        losBlockedTime = 0f;
        hasLineOfSight = CheckLineOfSight();
        losCheckTimer = lineOfSightCheckInterval;
    }

    private void LoseTarget()
    {
        currentTarget = null;
        hasTarget = false;
        hasLineOfSight = !requireLineOfSight;
        losBlockedTime = 0f;
        searchTimer = 0f; // retry right away, then every targetSearchInterval

        if (currentState == EnemyState.Chase || currentState == EnemyState.Attack)
            ChangeState(EnemyState.Idle);
    }

    private static bool IsUsable(Transform t) => t != null && t.gameObject.activeInHierarchy;

    // ------------------------------------------------------------------ Line of sight

    private void UpdateLineOfSight(float dt)
    {
        if (!requireLineOfSight || !HasUsableTarget)
        {
            hasLineOfSight = !requireLineOfSight;
            losBlockedTime = 0f;
            return;
        }

        // While Idle and out of detection range, skip casts; check immediately once in range.
        if (currentState == EnemyState.Idle && PlanarSqrDistanceToTarget() > detectionRange * detectionRange)
        {
            hasLineOfSight = false;
            losCheckTimer = 0f;
            losBlockedTime = 0f;
            return;
        }

        losCheckTimer -= dt;
        if (losCheckTimer <= 0f)
        {
            losCheckTimer = lineOfSightCheckInterval;
            hasLineOfSight = CheckLineOfSight();
        }

        if (hasLineOfSight) losBlockedTime = 0f;
        else losBlockedTime += dt;
    }

    private bool CheckLineOfSight()
    {
        if (!requireLineOfSight) return true;
        if (!HasUsableTarget) return false;

        Vector3 from = EyePosition;
        Vector3 to = currentTarget.position;

        if (plane == EnemyPlane.XY_2D)
        {
            losFilter2D.SetLayerMask(obstacleLayers);
            losFilter2D.useTriggers = false;
            int count = Physics2D.Linecast((Vector2)from, (Vector2)to, losFilter2D, losHits2D);
            for (int i = 0; i < count; i++)
            {
                Collider2D c = losHits2D[i].collider;
                if (c != null && !IsSelfOrTarget(c.transform)) return false;
            }
            return true;
        }

        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < 0.0001f) return true;

        int hits = Physics.RaycastNonAlloc(from, delta / distance, losHits3D, distance, obstacleLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits; i++)
        {
            Collider c = losHits3D[i].collider;
            if (c != null && !IsSelfOrTarget(c.transform)) return false;
        }
        return true;
    }

    private bool IsSelfOrTarget(Transform hit)
    {
        if (hit.IsChildOf(transform)) return true;
        if (currentTarget == null) return false;
        // Target's own colliders, or a collider on one of its parents (e.g. an XR rig root when the target is the camera).
        return hit.IsChildOf(currentTarget) || currentTarget.IsChildOf(hit);
    }

    // ------------------------------------------------------------------ Movement & facing

    private void ResolveMotionMode()
    {
        body3D = GetComponent<Rigidbody>();
        body2D = GetComponent<Rigidbody2D>();

        if (plane == EnemyPlane.XY_2D)
        {
            motionMode = body2D != null ? MotionMode.Rigidbody2D
                       : body3D != null ? MotionMode.Rigidbody3D
                       : MotionMode.Transform;
        }
        else
        {
            motionMode = body3D != null ? MotionMode.Rigidbody3D : MotionMode.Transform;
            if (body2D != null)
                Debug.LogWarning($"{name}: Rigidbody2D found but Plane is XZ_3D; moving the Transform instead. Set Plane to XY_2D.", this);
        }
    }

    /// <summary>Moves and turns toward the current goals. Called from Update (Transform) or FixedUpdate (Rigidbody/Rigidbody2D).</summary>
    private void StepMotion(float dt)
    {
        if (currentState == EnemyState.Dead || dt <= 0f) return;

        Vector3 position = GetBodyPosition();

        if (TryGetGoalPoint(moveGoal, out Vector3 movePoint))
        {
            bool chasing = moveGoal == Goal.Target;
            float speed = chasing ? moveSpeed : wanderSpeed;
            float stopAt = chasing ? stoppingDistance : 0f;

            Vector3 toGoal = Flatten(movePoint - position);
            float distance = toGoal.magnitude;
            float travel = distance - stopAt;
            if (travel > 0.0001f && speed > 0f)
            {
                float step = Mathf.Min(speed * dt, travel);
                MoveBody(position, toGoal * (step / distance));
            }
        }

        if (TryGetGoalPoint(faceGoal, out Vector3 facePoint))
            FaceDirection(Flatten(facePoint - position), dt);
    }

    private bool TryGetGoalPoint(Goal goal, out Vector3 point)
    {
        switch (goal)
        {
            case Goal.Target:
                if (HasUsableTarget)
                {
                    point = currentTarget.position;
                    return true;
                }
                break;
            case Goal.WanderPoint:
                point = wanderPoint;
                return true;
        }
        point = default;
        return false;
    }

    private Vector3 GetBodyPosition()
    {
        switch (motionMode)
        {
            case MotionMode.Rigidbody3D:
                return body3D.position;
            case MotionMode.Rigidbody2D:
                Vector2 p = body2D.position;
                return new Vector3(p.x, p.y, transform.position.z);
            default:
                return transform.position;
        }
    }

    /// <summary>Delta is already flattened, so the ignored axis only changes through the body's own gravity.</summary>
    private void MoveBody(Vector3 position, Vector3 delta)
    {
        switch (motionMode)
        {
            case MotionMode.Rigidbody3D:
                body3D.MovePosition(position + delta);
                break;
            case MotionMode.Rigidbody2D:
                body2D.MovePosition(body2D.position + new Vector2(delta.x, delta.y));
                break;
            default:
                transform.position = position + delta;
                break;
        }
    }

    private void FaceDirection(Vector3 direction, float dt)
    {
        if (direction.sqrMagnitude < MinFacingSqr) return;
        float maxDegrees = turnSpeed * dt;

        if (plane == EnemyPlane.XZ_3D)
        {
            Quaternion desired = Quaternion.LookRotation(direction, Vector3.up);
            if (motionMode == MotionMode.Rigidbody3D)
                body3D.MoveRotation(Quaternion.RotateTowards(body3D.rotation, desired, maxDegrees));
            else
                transform.rotation = Quaternion.RotateTowards(transform.rotation, desired, maxDegrees);
            return;
        }

        if (flipSpriteInsteadOfRotating)
        {
            if (Mathf.Abs(direction.x) < FlipDeadZone) return;
            Vector3 scale = transform.localScale;
            float facingX = Mathf.Abs(scale.x) * (direction.x > 0f ? 1f : -1f);
            if (scale.x != facingX)
            {
                scale.x = facingX;
                transform.localScale = scale;
            }
            return;
        }

        float desiredAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        switch (motionMode)
        {
            case MotionMode.Rigidbody2D:
                body2D.MoveRotation(Mathf.MoveTowardsAngle(body2D.rotation, desiredAngle, maxDegrees));
                break;
            case MotionMode.Rigidbody3D:
            {
                Vector3 e = body3D.rotation.eulerAngles;
                body3D.MoveRotation(Quaternion.Euler(e.x, e.y, Mathf.MoveTowardsAngle(e.z, desiredAngle, maxDegrees)));
                break;
            }
            default:
            {
                Vector3 e = transform.eulerAngles;
                transform.rotation = Quaternion.Euler(e.x, e.y, Mathf.MoveTowardsAngle(e.z, desiredAngle, maxDegrees));
                break;
            }
        }
    }

    // ------------------------------------------------------------------ Planar maths

    private Vector3 Flatten(Vector3 v)
    {
        if (plane == EnemyPlane.XZ_3D) v.y = 0f;
        else v.z = 0f;
        return v;
    }

    private Vector3 PlanarVector(float a, float b) =>
        plane == EnemyPlane.XZ_3D ? new Vector3(a, 0f, b) : new Vector3(a, b, 0f);

    private float PlanarSqrDistanceToTarget() =>
        HasUsableTarget ? Flatten(currentTarget.position - transform.position).sqrMagnitude : float.PositiveInfinity;

    // ------------------------------------------------------------------ Gizmos

    private void OnDrawGizmosSelected()
    {
        Vector3 center = transform.position;

        Gizmos.color = Color.yellow;
        DrawPlanarCircle(center, detectionRange);
        Gizmos.color = Color.grey;
        DrawPlanarCircle(center, loseSightRange);
        Gizmos.color = Color.red;
        DrawPlanarCircle(center, attackRange);

        if (idleBehavior == IdleBehavior.Wander)
        {
            Gizmos.color = Color.cyan;
            DrawPlanarCircle(Application.isPlaying && started ? spawnPosition : center, wanderRadius);
        }

        if (Application.isPlaying && HasUsableTarget)
        {
            Gizmos.color = LineOfSightOk ? Color.green : Color.magenta;
            Gizmos.DrawLine(EyePosition, currentTarget.position);
        }
    }

    private void DrawPlanarCircle(Vector3 center, float radius)
    {
        if (radius <= 0f) return;
        const int segments = 48;
        Vector3 previous = center + PlanarVector(radius, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float angle = i * (2f * Mathf.PI / segments);
            Vector3 next = center + PlanarVector(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
            Gizmos.DrawLine(previous, next);
            previous = next;
        }
    }
}
