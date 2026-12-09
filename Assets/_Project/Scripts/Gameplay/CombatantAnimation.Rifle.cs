using Game.Core;
using Game.Net;
using UnityEngine;

namespace Game.Gameplay
{
    // A long gun in both hands (ADR-083, #111). The character file has only one-handed pistol clips (the upper layer's
    // Idle_Gun / Idle_Gun_Pointing), which showed a rifle hanging from one hand over a frozen torso. With a long gun
    // the upper layer stays off, so the torso moves with the base layer's walk and run, and the weapon is placed in
    // code relative to the right shoulder (the torso turned right a little, as a shooter stands bladed): low ready (muzzle down, turned in across the body) unless aiming or firing,
    // shouldered and level when aiming. The right hand is put on the grip (the weapon model hangs from it) and the
    // left on the handguard with two-bone IK. The torso pitches with speed, rolls into a sidestep and leans into a
    // start; the weapon bobs with the steps. Numbers: rules.json "RifleHold" (RifleHoldRules).
    public partial class CombatantAnimation
    {
        const float RifleWeightPerSecond = 7f;
        const float ActionWeightPerSecond = 8f;
        public const string LeftHandGripName = "LeftHandGrip";
        static readonly int ActionSpeedId = Animator.StringToHash(ActionSpeed);
        string _actionState = ActionNone;
        float _actionWeight;
        bool _actionWanted;
        // Weight of the Action layer (0..1) and the state it is in; for the tests and pose review.
        public float ActionLayerWeight => _actionWeight;
        public string ActionStateShown => _actionState;
        const float MinLongGunMeters = 0.4f;
        const int MaxWeaponId = 32;
        const float MinPistolMeters = 0.1f, PistolSupportAhead = 0.02f, PistolCupSide = 0.025f;
        const float LowReadySquare = 0.7f;     // share of the shoulders' turn away from the hold taken out at low ready   // shorter (the pistol) keeps the one-handed clip pose
        const float StockPocketZ = 0.03f;      // the butt's spot in front of the right shoulder joint when shouldered
        const float AccelSmoothPerSecond = 8f;
        const float PalmBelowBore = 0.03f;     // the left palm holds the handguard this far under the bore line

        Transform _upperArmR, _wristR;
        float _shoulderRestYaw;      // shoulder line's turn from the facing in the saved pose (degrees, right positive)
        Quaternion _wristRBind;      // right wrist relative to the character in the saved pose, weapon pointing forward
        Quaternion[] _gunBind;       // per weapon id: the right wrist (relative to the character) at which that weapon points straight ahead
        Quaternion[] _toAim;         // per weapon id: turns the saved pose's frame into the aim frame (the weapon model's own pose when it was fitted)
        WeaponVisual _weapons;
        float[] _supportAhead;       // per weapon id: the left hand this far along the weapon from the grip; 0 = not held in both hands
        float[] _rearBack;           // per weapon id: how far the rear of the model is behind the right hand (m), for seating the stock (#226)
        bool[] _isPistol;            // per weapon id: a hand gun, held in both hands with PistolHold's numbers (#218)
        bool _rifleWanted;           // a long gun in hand and nothing else posing the arms
        float _rifle;                // 0..1: how much of the two-handed hold is shown
        float _ready;                // 0 low ready .. 1 shouldered
        float _sprintShown;          // 0..1, eased
        float _kick;                 // 0..1 after a shot
        Vector3 _smoothVelocity, _smoothAccel;
        // Reload and draw (#200): the replicated Reloading flag starts the clock on every side; the weapon's own times set the pace.
        bool _wasReloading;
        float _reloadStart = -1f, _reloadSeconds = 1f, _drawStart = -10f, _drawSeconds = 0.4f;
        int _lastDrawnId;
        ReloadKind _reloadKind;
        GameObject _magModel;

        // How far through the reload (0..1) and the draw (0..1; 1 when not drawing) this combatant is, for the review shots and first person.
        public float ReloadProgress { get; private set; } = -1f;
        public float DrawProgress { get; private set; } = 1f;
        // 0..1 while a long gun is being lowered after the holster key (1 when not), and the weapon id still held for it.
        public float HolsterProgress { get; private set; } = 1f;
        public const float HolsterSeconds = 0.3f;
        const float SwapLowerShare = 0.4f; // swapping guns: at most this share of the new weapon's draw time lowers the old one
        float _swapLower = HolsterSeconds;
        int _holsterId;
        float _holsterStart = -10f;
        // The weapon in the hands for the poses: the active one, or the one being put away.
        // Swapping guns, the old one stays in the hand while it lowers (WEAPON_MOTION_AUDIT #1): it popped out in one frame.
        // A switch that lands after this frame's Update (TrackAction) also keeps the old gun until the lowering starts next frame.
        public int HeldId => _itemHidesWeapon ? 0 : _holsterId != 0 ? _holsterId
            : SwapNotSeenYet ? _lastDrawnId : _combatant.ActiveWeaponId;
        bool SwapNotSeenYet => _lastDrawnId != 0 && _combatant.ActiveWeaponId != 0 && _combatant.ActiveWeaponId != _lastDrawnId && !_combatant.Dead.Value && LongGunInHand(_lastDrawnId);
        public ActionPose ActionShown { get; private set; }
        // Weapon inspection (#200): 0..1 through it, -1 when not inspecting. Cosmetic and local (own view): not replicated.
        public float InspectProgress { get; private set; } = -1f;
        float _inspectStart = -10f;
        int _inspectId;

        // The inspect key: a firearm in hand, nothing else going on with it.
        public void StartInspect()
        {
            int id = HeldId;
            var def = id != 0 ? GameData.Weapons.Find(id) : null;
            if (def == null || def.IsMelee || ReloadProgress >= 0f || DrawProgress < 1f || HolsterProgress < 1f) return;
            _inspectStart = Time.time; _inspectId = id;
        }

        // How much of the two-handed long gun hold is shown (0..1) and how far it is raised (0 low ready, 1 shouldered).
        public float RifleHoldShown => _rifle;
        public float RifleReady => _ready;
        // The raise eased in and out (WEAPON_MOTION_AUDIT #2): the linear one started and stopped the weapon in a single frame.
        float ReadyShown => Mathf.SmoothStep(0f, 1f, _ready);
        // The hold pose shown this frame (angles and stock offset, RifleHoldRules).
        public RifleHoldPose RiflePose { get; private set; }

        void FindArms()
        {
            // The arm and hand bones the seated grips use (CombatantAnimation.Vehicle.cs): Reach and Grip work on them.
            if (!_gripBonesLooked) FindGripBones();
            _upperArmR = _bones[ArmRight];
            _wristR = _wrist[1];
            _weapons = GetComponent<WeaponVisual>();
            if (_wristR == null || _upperArmR == null || _wrist[0] == null || _weapons == null) return;
            // Saved pose = the aiming reference pose: the weapons point along the character's forward from the right hand.
            _wristRBind = Quaternion.Inverse(transform.rotation) * _wristR.rotation;
            _shoulderRestYaw = ShoulderYaw();
            _supportAhead = new float[MaxWeaponId + 1];
            _gunBind = new Quaternion[MaxWeaponId + 1];
            _toAim = new Quaternion[MaxWeaponId + 1];
            _isPistol = new bool[MaxWeaponId + 1];
            _rearBack = new float[MaxWeaponId + 1];
            for (int id = 1; id <= MaxWeaponId; id++)
            {
                var model = _weapons.ModelFor(id);
                var def = GameData.Weapons.Find(id);
                _gunBind[id] = _wristRBind; _toAim[id] = Quaternion.identity;
                if (model != null && _weapons.TryFit(id, out var fit) && fit.Rotation != default)
                {
                    // The roster characters are saved in their T-pose, not in the pose the weapons were fitted in: the weapon sits on the hand
                    // where it was fitted, so ask the weapon itself which wrist turn makes it point ahead (it was fitted muzzle along +Z).
                    var rel = Quaternion.Inverse(_wristR.rotation) * model.transform.rotation;
                    _gunBind[id] = fit.Rotation * Quaternion.Inverse(rel);
                    _toAim[id] = model.transform.rotation * Quaternion.Inverse(transform.rotation * fit.Rotation);
                }
                if (model == null || def == null || def.IsMelee || !Span(model, _toAim[id], out float back, out float front)) continue;
                if (front - back < MinLongGunMeters)
                {
                    // A hand gun: the left hand cups the right (no handguard to hold).
                    if (front - back >= MinPistolMeters) { _supportAhead[id] = PistolSupportAhead; _isPistol[id] = true; }
                    continue;
                }
                _rearBack[id] = Mathf.Max(0f, -back);
                // Close in front of the grip: the short arms reach no further (the rest of the barrel sticks out past it).
                _supportAhead[id] = Mathf.Clamp(front * 0.3f, 0.1f, 0.16f);
            }
            // LeftHandGrip (ADR-189): where the support palm goes, a child of each two-handed weapon so it follows the weapon
            // wherever the right hand takes it. Position as the saved pose has the hold (the weapon points along the facing).
            for (int id = 1; id <= MaxWeaponId; id++)
            {
                var model = _weapons.ModelFor(id);
                if (model == null || _supportAhead[id] <= 0f) continue;
                var grip = model.transform.Find(LeftHandGripName);
                if (grip == null) { grip = new GameObject(LeftHandGripName).transform; grip.SetParent(model.transform, false); }
                var offset = _isPistol[id] ? new Vector3(-PistolCupSide, -0.01f, _supportAhead[id]) : new Vector3(0f, -PalmBelowBore, _supportAhead[id]);
                grip.SetPositionAndRotation(_wristR.position + _toAim[id] * (transform.rotation * offset), _toAim[id] * transform.rotation);
            }
        }

        // How far the weapon model reaches behind (negative) and in front of the right hand, along the character's forward.
        bool Span(GameObject model, Quaternion toAim, out float back, out float front)
        {
            back = float.MaxValue; front = float.MinValue;
            var undo = Quaternion.Inverse(toAim);
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                var b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float z = transform.InverseTransformDirection(undo * (filter.transform.TransformPoint(corner) - _wristR.position)).z;
                    back = Mathf.Min(back, z);
                    front = Mathf.Max(front, z);
                }
            }
            return front > back;
        }

        // Which way the shoulder line faces, degrees from the character's facing, right positive.
        float ShoulderYaw()
        {
            var across = transform.InverseTransformDirection(_upperArmR.position - _bones[ArmLeft].position);
            return Mathf.Atan2(-across.z, across.x) * Mathf.Rad2Deg;
        }

        // Held in both hands: a long gun, or a pistol (#218).
        bool LongGunInHand(int id) => _supportAhead != null && id > 0 && id < _supportAhead.Length && _supportAhead[id] > 0f;
        bool PistolInHand(int id) => LongGunInHand(id) && _isPistol[id];
        RifleHoldRules HoldRules(int id) => PistolInHand(id) ? GameData.Rules.PistolHold : GameData.Rules.RifleHold;

        // Update: how much of the hold to show and how far raised. `armed` = a gun (not melee) in hand, alive.
        void TrackRifle(bool armed, bool aiming, Vector3 localVelocity)
        {
            var r = HoldRules(HeldId);
            float dt = Time.deltaTime;
            // Not while the Action layer plays a reload clip: the clip carries both hands then (ADR-188).
            _rifleWanted = armed && LongGunInHand(HeldId) && _prone < 0.5f && _seated < 0.5f && _parkour < 0.5f && !_actionWanted;
            _rifle = Mathf.MoveTowards(_rifle, _rifleWanted ? 1f : 0f, RifleWeightPerSecond * dt);
            // The local player's aim key raises it on the press, before the tap/hold decision makes it an aim (#121).
            var local = PlayerController.Local;
            aiming |= _combatant == Combatant.LocalPlayer && local != null && local.AimKeyDown;
            _ready = RifleHold.ReadyStep(_ready, aiming, dt, r);
            float speed = new Vector2(localVelocity.x, localVelocity.z).magnitude;
            var loco = GameData.Rules.Locomotion;
            float sprint = loco.SprintSpeed > loco.WalkSpeed ? Mathf.InverseLerp(loco.WalkSpeed * 1.05f, loco.SprintSpeed * 0.9f, speed) : 0f;
            _sprintShown = Mathf.MoveTowards(_sprintShown, sprint, 5f * dt);
            if (r.KickSeconds > 0f) _kick = Mathf.MoveTowards(_kick, 0f, dt / r.KickSeconds);
            // Acceleration in the character's axes, smoothed: what the torso leans into.
            if (dt > 0f)
            {
                float k = 1f - Mathf.Exp(-AccelSmoothPerSecond * dt);
                var accel = (localVelocity - _smoothVelocity) / dt;
                _smoothVelocity = localVelocity;
                _smoothAccel = Vector3.Lerp(_smoothAccel, accel, k);
            }
            RiflePose = RifleHold.Pose(speed, _sprintShown, ReadyShown, r);
            TrackAction();
        }

        // The Action layer (reload clips, ADR-188): picks the clip by stance, stretches it to the weapon's reload time and fades the layer
        // in and out. The rifle hold's own reload motion (ReloadMotion) stays for the first-person arms, which read ReloadProgress.
        void DriveAction(bool dead)
        {
            if (_animator.layerCount <= ActionLayer) return;
            int id = _combatant.ActiveWeaponId;
            _actionWanted = !dead && ReloadProgress >= 0f && _seated < 0.5f && _swimAmount < 0.5f && _parkour < 0.5f && !HoldsMelee && LongGunInHand(id);
            if (_actionWanted)
            {
                string state = _prone > 0.5f ? ReloadProne : _crouch > 0.5f ? ReloadCrouch : ReloadStand;
                if (_actionState != state)
                {
                    _animator.CrossFadeInFixedTime(state, 0.1f, ActionLayer, 0f);
                    _actionState = state;
                    float length = ReloadClipLength(state);
                    _animator.SetFloat(ActionSpeedId, _reloadKind == ReloadKind.Shell || length <= 0f ? 1f : length / Mathf.Max(0.3f, _reloadSeconds));
                }
            }
            else if (_actionState != ActionNone && _actionWeight <= 0.001f)
            {
                _animator.Play(ActionNone, ActionLayer, 0f);
                _actionState = ActionNone;
            }
            _actionWeight = Mathf.MoveTowards(_actionWeight, _actionWanted ? 1f : 0f, ActionWeightPerSecond * Time.deltaTime);
            _animator.SetLayerWeight(ActionLayer, _actionWeight);
        }

        float ReloadClipLength(string state)
        {
            string clip = state == ReloadProne ? "ProneReloadingRifle" : state == ReloadCrouch ? "ReloadRifleCrouch" : "ReloadingRifleStand";
            foreach (var c in _animator.runtimeAnimatorController.animationClips)
                if (c.name == clip) return c.length;
            return 0f;
        }

        void TrackAction()
        {
            int id = _combatant.ActiveWeaponId;
            var def = id != 0 ? GameData.Weapons.Find(id) : null;
            bool reloading = _combatant.Reloading.Value && def != null;
            if (reloading && !_wasReloading)
            {
                _reloadStart = Time.time;
                _reloadKind = def.ReloadsByShell ? ReloadKind.Shell : PistolInHand(id) ? ReloadKind.Pistol : ReloadKind.Magazine;
                _reloadSeconds = Mathf.Max(0.3f, def.ReloadSeconds(_combatant.ActiveMag));
            }
            _wasReloading = reloading;
            // A shell reload runs as long as the flag does; the rest end at their time (or earlier if cancelled).
            ReloadProgress = reloading ? (_reloadKind == ReloadKind.Shell ? 0.5f : Mathf.Clamp01((Time.time - _reloadStart) / _reloadSeconds)) : -1f;
            if (id != _lastDrawnId)
            {
                // Putting a gun away (to empty hands, #200, or to another weapon): it stays in the hand and lowers instead of vanishing.
                bool lowerOld = _lastDrawnId != 0 && !_combatant.Dead.Value && LongGunInHand(_lastDrawnId);
                _holsterId = lowerOld ? _lastDrawnId : 0;
                _holsterStart = Time.time;
                if (id != 0)
                {
                    // The new weapon is drawn in what is left of its own draw time, so it is ready when the server says it is.
                    float draw = Mathf.Max(0.25f, def != null ? def.DrawSeconds : 0.4f);
                    _swapLower = lowerOld ? Mathf.Min(HolsterSeconds, SwapLowerShare * draw) : 0f;
                    _drawStart = Time.time + _swapLower;
                    _drawSeconds = draw - _swapLower;
                }
                else _swapLower = HolsterSeconds;
                _lastDrawnId = id;
            }
            DrawProgress = Mathf.Clamp01((Time.time - _drawStart) / _drawSeconds);
            HolsterProgress = _holsterId != 0 ? Mathf.Clamp01((Time.time - _holsterStart) / Mathf.Max(0.05f, _swapLower)) : 1f;
            if (HolsterProgress >= 1f) _holsterId = 0;
            // A reload, a switch or a shot (the kick) ends the inspection.
            float inspect = (Time.time - _inspectStart) / ReloadMotion.InspectSeconds;
            if (reloading || id != _inspectId || _kick > 0.5f) _inspectStart = -10f;
            InspectProgress = _inspectStart >= 0f && inspect < 1f ? inspect : -1f;
            // Every frame, also while the reload clip carries the arms (ADR-188) and the hold is off: the eye view's arms
            // and the magazine read it.
            CurrentAction();
        }

        int _clipMag; // 0 on the gun, 1 in the hand at the well, 2 in the hand away, 3 seated
        float _clipToWell;
        // For the review shots: the magazine's phase in a third person reload clip, and the palm's distance to the well (m).
        public int ClipMagPhase => _clipMag;
        public GameObject ReloadMagModel => _magModel;
        public float ClipMagToWell => _clipToWell;
        public const float ClipMagOut = 0.12f, ClipMagIn = 0.47f;

        // Third person while the reload clip carries both hands (the hold is off): the magazine rides in the left hand
        // from when it leaves the well to when it is seated (#200), held upright like the gun's.
        void PoseClipMagazine()
        {
            if (_actionWeight < 0.5f || _wrist == null || _wrist[0] == null || _weapons == null || _weapons.AtEye) return;
            var hand = _wrist[0];
            // The palm: a little past the wrist toward the fingers (the first child bone).
            var palm = hand.childCount > 0 ? Vector3.Lerp(hand.position, hand.GetChild(0).position, 0.6f) : hand.position;
            // The clip has its own timing (measured on the standing clip, ReloadStand: the hand is at the well around 0.1,
            // away at the pouch 0.22..0.42, back at the well about 0.47, then up to the charging handle). The crouched and
            // prone clips are assumed to follow it.
            var mag = _weapons.MagazineOf(HeldId);
            _clipMag = ReloadProgress < 0f || mag == null ? 0 : ReloadProgress < ClipMagOut ? 0 : ReloadProgress < ClipMagIn ? (ReloadProgress < 0.22f ? 1 : 2) : 3;
            if (mag != null) _clipToWell = Vector3.Distance(palm, mag.OnGun.transform.TransformPoint(mag.Mesh.bounds.center));
            bool inHand = _clipMag == 1 || _clipMag == 2;
            if (!inHand) { ShowMag(false, Vector3.zero, Quaternion.identity, false); return; }
            var turn = _weapons.TryEjectionPort(out _, out _, out var up, out var forward) ? Quaternion.LookRotation(forward, up) : transform.rotation;
            ShowMag(true, palm, turn, PistolInHand(HeldId));
        }

        // The reload or draw pose for this frame (identity when neither is on).
        BoltFx _bolt;
        ActionPose CurrentAction()
        {
            ActionPose a = default;
            if (_bolt == null) _bolt = GetComponent<BoltFx>();
            if (ReloadProgress >= 0f)
                a = ReloadMotion.Reload(_reloadKind == ReloadKind.Shell ? Mathf.Clamp01(Mathf.Min(1f, (Time.time - _reloadStart) / 0.3f)) : ReloadProgress, _reloadKind, Time.time - _reloadStart);
            else if (_bolt != null && _bolt.Progress >= 0f) a = BoltMotion.Pose(_bolt.Progress); // ADR-488
            else if (HolsterProgress < 1f) a = ReloadMotion.Draw(1f - HolsterProgress);
            else if (DrawProgress < 1f) a = ReloadMotion.Draw(DrawProgress);
            else if (InspectProgress >= 0f) a = ReloadMotion.Inspect(InspectProgress);
            ActionShown = a;
            return a;
        }

        void ShowMag(bool visible, Vector3 at, Quaternion turn, bool pistol)
        {
            // The gun's own magazine, split off its model (#200): off the gun while the hand holds it, back on when seated.
            var mag = visible || _magShownOnGun != null ? (_weapons != null ? _weapons.MagazineOf(HeldId) : null) : null;
            if (_magShownOnGun != null && (mag == null || _magShownOnGun != mag.OnGun)) { _magShownOnGun.SetActive(true); _magShownOnGun = null; }
            if (mag != null && mag.OnGun != null) { mag.OnGun.SetActive(!visible); _magShownOnGun = visible ? mag.OnGun : null; }
            if (visible && _magModel == null)
            {
                var model = _weapons != null ? _weapons.ModelFor(HeldId) : null;
                var source = model != null ? model.GetComponentInChildren<Renderer>() : null;
                _magModel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _magModel.name = "ReloadMagazine";
                Destroy(_magModel.GetComponent<Collider>());
                if (source != null) _magModel.GetComponent<Renderer>().sharedMaterial = source.sharedMaterial;
                _magModel.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _cubeMesh = _magModel.GetComponent<MeshFilter>().sharedMesh;
            }
            if (_magModel == null) return;
            _magModel.SetActive(visible);
            if (!visible) return;
            var filter = _magModel.GetComponent<MeshFilter>();
            var renderer = _magModel.GetComponent<MeshRenderer>();
            if (mag != null && mag.Mesh != null)
            {
                // The split magazine itself, in the weapon's own frame, its middle at the hand.
                if (filter.sharedMesh != mag.Mesh) { filter.sharedMesh = mag.Mesh; renderer.sharedMaterials = mag.Materials; }
                var rot = turn * mag.Rotation;
                _magModel.transform.localScale = mag.Scale;
                _magModel.transform.SetPositionAndRotation(at - rot * Vector3.Scale(mag.Scale, mag.Center), rot);
                return;
            }
            if (filter.sharedMesh != _cubeMesh) filter.sharedMesh = _cubeMesh;
            _magModel.transform.localScale = pistol ? new Vector3(0.025f, 0.07f, 0.04f) : new Vector3(0.035f, 0.11f, 0.06f);
            _magModel.transform.SetPositionAndRotation(at, turn);
        }
        GameObject _magShownOnGun; // the gun magazine hidden while the hand holds it
        Mesh _cubeMesh;

        // First person: the magazine rides in a spot low on the left of the view while the reload swaps it.
        public void ShowMagAtEye(Transform cam, bool visible) =>
            ShowMag(visible, cam.TransformPoint(new Vector3(-0.1f, -0.2f, 0.35f)), cam.rotation, PistolInHand(HeldId));

        // First person with arms: the magazine rides in the support hand's spot (#216).
        public void ShowMagAt(bool visible, Vector3 at, Quaternion turn) => ShowMag(visible, at, turn, PistolInHand(HeldId));

        // How far along the weapon the support hand holds from the grip (m), 0 = not held in two hands; pistols cup the right hand.
        public float SupportAheadOf(int id) => LongGunInHand(id) ? _supportAhead[id] : 0f;
        public bool IsPistolGrip(int id) => PistolInHand(id);
        public const float SupportPalmBelowBore = PalmBelowBore, SupportPistolCupSide = PistolCupSide;

        void OnDisable() { if (_magModel != null) Destroy(_magModel); }

        // The locomotion cycle (0..1, two steps) the base layer is at, for the bob.
        float StridePhase()
        {
            if (_base != Locomotion) return 0f;
            float t = _animator.GetCurrentAnimatorStateInfo(BaseLayer).normalizedTime;
            return t - Mathf.Floor(t);
        }

        // Where this combatant looks, degrees up: the local player's own view, the replicated one for everyone else.
        float LookPitch()
        {
            var local = PlayerController.Local;
            if (_combatant == Combatant.LocalPlayer && local != null) return local.Pitch;
            return _stance != null ? _stance.LookPitch.Value : 0f;
        }

        // LateUpdate, after the torso and leg turns: lean the torso, then place the weapon and both hands.
        void PoseRifle()
        {
            if (_rifle <= 0.001f || _wristR == null || _upperArmR == null || _wrist[0] == null) return;
            var r = HoldRules(HeldId);
            var v = _motion.LocalVelocity;
            float speed = new Vector2(v.x, v.z).magnitude;
            float lean = 1f - _crouch * 0.5f;
            Turn(Torso, RifleHold.TorsoPitch(speed, _sprintShown, _smoothAccel.z, r) * _rifle * lean, transform.right);
            // Rolling right tips the top clockwise seen from behind: a negative turn about the forward axis.
            Turn(Torso, -RifleHold.StrafeRoll(v.x, r) * _rifle, transform.forward);
            // The shoulders to the hold's twist from the facing, measured on the shoulder line itself: the run clip
            // turns the hips (27 degrees) and the chest with the stride. Low ready keeps some of the stride's swing.
            var pose = RiflePose;
            float ready = ReadyShown;
            float square = Mathf.Lerp(LowReadySquare, 1f, ready) * _rifle;
            Turn(Torso, Mathf.DeltaAngle(ShoulderYaw(), _shoulderRestYaw + pose.Twist) * square, transform.up);

            // The look pitch (#121, ADR-096): all of it shouldered, part of it at low ready. The chest takes a share
            // (looking up tips it back: a negative turn about the right axis), the arms and weapon the rest.
            float look = RifleHold.FollowedPitch(LookPitch(), ready, r) * _rifle;
            Turn(Torso, -look * r.TorsoPitchShare, transform.right);
            var frame = transform.rotation * Quaternion.AngleAxis(-look, Vector3.right);

            float amount = Mathf.Clamp01(speed / Mathf.Max(0.1f, r.MoveFullSpeed)) * (1f - 0.6f * ready);
            RifleHold.Bob(StridePhase(), amount, r, out float down, out float side, out float bobRoll);
            var act = CurrentAction();
            // Breathing lifts and lowers the hands a little (#231).
            down -= Breath * 0.004f * (1f - amount);
            var turn = frame * Quaternion.Euler(pose.Pitch - r.KickPitchDeg * _kick + act.PitchDeg, pose.Yaw, pose.Roll + bobRoll + act.RollDeg);
            var axis = turn * Vector3.forward;
            int id = HeldId;
            if (!LongGunInHand(id)) return;
            // Shouldered, the butt goes into the shoulder pocket: a long stock (the bullpup's) pushes the grip forward until it does (#226).
            float stock = _isPistol[id] ? 0f : Mathf.Max(0f, StockPocketZ + _rearBack[id] - pose.Z) * ready;
            var grip = _upperArmR.position + frame * new Vector3(pose.X + side, pose.Y - down - act.Down, pose.Z + stock)
                - axis * (r.KickBackMeters * _kick);
            var gripTurn = turn * _gunBind[id];

            // Right hand: on the grip, turned so the weapon (hanging from it) points along the hold.
            Reach(1, ArmRight, grip, _rifle);
            _wristR.rotation = Quaternion.Slerp(_wristR.rotation, gripTurn, _rifle);
            // Left hand: round the handguard from below, palm up and toward the weapon, fingers closed.
            var up = turn * Vector3.up;
            var across = turn * Vector3.right;
            // Sprinting the left hand lets go and swings with the run clip (#222): the weapon is carried by the right hand.
            float support = _rifle * (1f - r.SprintSupportRelease * _sprintShown * (1f - _ready));
            // The target is the weapon's own LeftHandGrip, so both hands end on the gun whatever the right wrist did.
            var gunGrip = _weapons.ModelFor(id) is GameObject gun ? gun.transform.Find(LeftHandGripName) : null;
            if (PistolInHand(id))
                // The left hand wraps the right from the left, palm in, fingers over the right fingers.
                Grip(0, ArmLeft, gunGrip != null ? gunGrip.position : grip - across * PistolCupSide + axis * _supportAhead[id] - up * 0.01f, axis, across, GripCurlDeg, support);
            else
                Grip(0, ArmLeft, gunGrip != null ? gunGrip.position : grip + axis * _supportAhead[id] - up * PalmBelowBore, axis, up + across, GripCurlDeg, support);
            if (act.LeftBlend > 0.001f)
            {
                // Reload: the left hand leaves the hold for the magazine well, the belt and the charging handle.
                var spot = grip + axis * act.LeftA + up * act.LeftU + across * act.LeftC;
                Grip(0, ArmLeft, spot, axis, up + across, GripCurlDeg * 0.6f, _rifle * act.LeftBlend * (1f - r.SprintSupportRelease * _sprintShown * (1f - _ready)));
                ShowMag(act.MagInHand && !_weapons.AtEye, spot - up * 0.02f, turn, PistolInHand(id));
            }
            else ShowMag(false, Vector3.zero, Quaternion.identity, false);
        }

        // For the pose review (FeelCapture): heights over the feet of the head joint, the right shoulder and the top of
        // the weapon in hand, meters.
        public string AimGeometry()
        {
            var model = _weapons != null ? _weapons.ModelFor(HeldId) : null;
            if (model == null || _head == null || _upperArmR == null) return "";
            float top = float.MinValue;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>()) top = Mathf.Max(top, renderer.bounds.max.y);
            float feet = transform.position.y;
            return $"head {_head.position.y - feet:F3} shoulder {_upperArmR.position.y - feet:F3} weapon top {top - feet:F3}";
        }

        void KickRifle()
        {
            if (LongGunInHand(HeldId)) _kick = 1f;
        }
    }
}
