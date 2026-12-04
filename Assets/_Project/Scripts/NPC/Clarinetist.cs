using Mirror;
using UnityEngine;
using Vineyard.Dining;
using Vineyard.UI;
using Vineyard.Winery;

namespace Vineyard.NPC
{
    /// <summary>
    /// The clarinet player by the rakı-balık table (Assets/ClarinetPlayer.fbx + Assets/Clarinet.fbx, a scene object
    /// placed by Tools > Vineyard > Setup Fishing).
    ///  * He strolls around the table and plays his song (<see cref="music"/>, looped) while rakı-balık is on
    ///    (<see cref="DinnerTable.MealActive"/>) — until somebody asks the fisherman to finish it.
    ///  * Click him: "Play in my ear!" — he walks up beside that player and plays right into their ear, much louder,
    ///    for <see cref="earSeconds"/> (click again to send him back).
    /// Only the two synced values below come from the host; the walk is worked out the same way on every client from
    /// the network time, so he needs no NetworkTransform. The body is animated procedurally (rig bones), like the villagers.
    /// </summary>
    public class Clarinetist : WineryStation
    {
        [Header("Scene (filled by Setup Fishing)")]
        public DinnerTable table;
        [Tooltip("Middle of the table (world).")]
        public Vector3 tableCentre;
        [Tooltip("He strolls on a circle this far from the table centre (clear of the chairs).")]
        public float ringRadius = 2.4f;
        public AudioSource music;
        [Tooltip("Where he comes from when rakı-balık is ordered, and goes back to (and vanishes) when it is finished.")]
        public Vector3 entryPoint;

        [Header("Walk")]
        public float walkSpeed = 0.9f;
        public float hurrySpeed = 1.7f;
        [Tooltip("Seconds he stays at one spot around the table.")]
        public float spotSeconds = 11f;
        public float strideDegrees = 26f;
        public float stepsPerMetre = 1.5f;

        [Header("Music")]
        public float normalVolume = 0.35f;
        [Tooltip("Volume for the player he plays to (2D: right in your ear).")]
        public float earVolume = 1f;
        public float earSeconds = 20f;
        [Tooltip("Tempo his body sways to.")]
        public float bpm = 96f;

        [SyncVar] uint earFor;
        [SyncVar] double earUntil;

        Transform model, hips, spine, chest, neck, head, thighL, thighR, shinL, shinR;
        Transform[] bones;
        Quaternion[] rest;
        Vector3 modelRest, lastPos;
        float speed, phase, play, ear;
        bool rigged;

        // ------------------------------------------------------------------ rig

        void Awake()
        {
            model = transform.Find("Model");
            if (model == null && transform.childCount > 0) model = transform.GetChild(0);
            if (model != null) modelRest = model.localPosition;
            hips = Bone("Hips"); spine = Bone("Spine"); chest = Bone("Chest"); neck = Bone("Neck"); head = Bone("Head");
            thighL = Bone("Thigh.L"); thighR = Bone("Thigh.R"); shinL = Bone("Shin.L"); shinR = Bone("Shin.R");
            bones = new[] { hips, spine, chest, neck, head, thighL, thighR, shinL, shinR };
            rest = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++) if (bones[i]) rest[i] = bones[i].localRotation;
            rigged = hips || spine || thighL;
            foreach (var a in GetComponentsInChildren<Animator>(true)) a.enabled = false;   // the pose is ours
            lastPos = transform.position;
            if (music) { music.playOnAwake = false; music.loop = true; music.volume = 0f; }
        }

        Transform Bone(string name)
        {
            if (model == null) return null;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        // ------------------------------------------------------------------ state

        public bool EarActive => earFor != 0 && Now < earUntil;
        /// <summary>He is around only during rakı-balık (or while still finishing an ear serenade).</summary>
        bool Wanted => (table != null && table.MealActive) || EarActive;
        bool present, leaving;
        Collider[] zones;

        void SetVisible(bool on)
        {
            if (model) model.gameObject.SetActive(on);
            zones ??= GetComponentsInChildren<Collider>(true);
            foreach (var z in zones) if (z) z.enabled = on;
        }
        bool Playing => present && !leaving && Wanted;

        Player.NetworkPlayer EarTarget()
        {
            if (!EarActive) return null;
            var spawned = isServer ? NetworkServer.spawned : NetworkClient.spawned;
            return spawned.TryGetValue(earFor, out var id) && id != null ? id.GetComponent<Player.NetworkPlayer>() : null;
        }

        // ------------------------------------------------------------------ interaction

        public override InteractionPrompt GetPrompt(WineryInteractable target, PlayerBucket bucket)
        {
            string title = string.IsNullOrEmpty(displayName) ? "Clarinet Player" : displayName;
            string status = Playing ? "♪ Bir ben bir Allah biliyor..." : "Plays while rakı-balık is on";
            if (!present || leaving) return Blocked(title, "", "He only comes for rakı-balık");
            if (EarActive)
            {
                if (bucket != null && earFor == bucket.netId) return Action(title, status, "Enough, thanks!");
                return Blocked(title, status, "He's playing in someone's ear");
            }
            return Action(title, status, "Kulağıma çal! (Play in my ear)");
        }

        [Server]
        public override string ServerInteract(WineryInteractable target, PlayerBucket bucket, out bool success, out string floatText)
        {
            success = false; floatText = null;
            if (target.part != InteractionPart.ClarinetEar || bucket == null) return null;
            if (table == null || !table.MealActive) return "He only plays during rakı-balık";
            if (EarActive)
            {
                if (earFor != bucket.netId) return "He's busy playing for someone else";
                earUntil = Now;
                success = true;
                return "He goes back to the table";
            }
            earFor = bucket.netId;
            earUntil = Now + earSeconds;
            success = true;
            floatText = "♪ ♫";
            return "Here he comes...";
        }

        // ------------------------------------------------------------------ walking (every client, same result)

        static int Hash(long x)
        {
            unchecked
            {
                ulong z = (ulong)x * 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return (int)((z ^ (z >> 31)) & 0x7FFFFFFF);
            }
        }

        static float AngleOf(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
        static Vector3 Dir(float deg) => new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0f, Mathf.Cos(deg * Mathf.Deg2Rad));

        void Start()
        {
            // Not there until rakı-balık is ordered.
            present = false;
            if (!Wanted) SetVisible(false);
            else { present = true; transform.position = Grounded(entryPoint); lastPos = transform.position; }
        }

        Vector3 Grounded(Vector3 p) { p.y = Ground(p); return p; }

        void Update()
        {
            // Arrives from the hut when rakı-balık starts; walks back and disappears when it is finished.
            if (Wanted && (!present || leaving))
            {
                if (!present) { transform.position = Grounded(entryPoint); lastPos = transform.position; SetVisible(true); }
                present = true; leaving = false;
            }
            else if (!Wanted && present) leaving = true;
            if (!present) { Music(null, Time.deltaTime); return; }

            float dt = Time.deltaTime;
            Vector3 pos = transform.position;
            Vector3 c = new Vector3(tableCentre.x, pos.y, tableCentre.z);
            var who = EarTarget();

            Vector3 goal, look;
            float spd = walkSpeed;
            if (who != null)
            {
                // Beside the player's head, a little in front, facing their ear.
                var cam = who.cameraRoot != null ? who.cameraRoot : who.transform;
                Vector3 f = cam.forward; f.y = 0f;
                f = f.sqrMagnitude > 1e-4f ? f.normalized : who.transform.forward;
                Vector3 right = Vector3.Cross(Vector3.up, f);
                goal = who.transform.position + right * 0.55f + f * 0.12f;
                look = cam.position;
                spd = hurrySpeed;
            }
            else if (leaving)
            {
                goal = entryPoint;
                look = entryPoint + (entryPoint - c);
                Vector3 left = entryPoint - pos; left.y = 0f;
                if (left.magnitude < 0.15f) { present = leaving = false; SetVisible(false); return; }
            }
            else
            {
                long slot = (long)System.Math.Floor(Now / Mathf.Max(2f, spotSeconds));
                float a = Hash(slot + GetInstanceIDStable()) % 360;
                goal = c + Dir(a) * ringRadius;
                look = new Vector3(tableCentre.x, pos.y + 1f, tableCentre.z);
            }
            goal.y = pos.y;

            // Around the table on the ring, then straight in (never through the table).
            Vector3 step = Vector3.zero;
            Vector3 fromC = pos - c; fromC.y = 0f;
            float r = fromC.magnitude;
            float myAngle = AngleOf(fromC);
            Vector3 toGoalC = goal - c; toGoalC.y = 0f;
            float diff = Mathf.DeltaAngle(myAngle, AngleOf(toGoalC));
            float maxStep = spd * dt;
            if (Mathf.Abs(diff) > 14f && ringRadius > 0.5f)
            {
                if (Mathf.Abs(r - ringRadius) > 0.25f)
                    step = Vector3.ClampMagnitude(c + Dir(myAngle) * ringRadius - pos, maxStep);
                else
                {
                    float da = Mathf.Sign(diff) * Mathf.Min(Mathf.Abs(diff), maxStep / ringRadius * Mathf.Rad2Deg);
                    step = c + Dir(myAngle + da) * ringRadius - pos;
                }
            }
            else
            {
                Vector3 v = goal - pos; v.y = 0f;
                if (v.magnitude > 0.06f) step = Vector3.ClampMagnitude(v, maxStep);
            }
            step.y = 0f;
            pos += step;
            pos.y = Ground(pos);
            transform.position = pos;

            // Face where he walks; standing, face the table (or the ear).
            Vector3 want = step.sqrMagnitude > 1e-6f ? step : look - pos;
            want.y = 0f;
            if (want.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(want), 240f * dt);

            Music(who, dt);
        }

        int GetInstanceIDStable() => (int)(netId * 7919u);

        float Ground(Vector3 p)
        {
            var t = Terrain.activeTerrain;
            return t != null ? t.SampleHeight(p) + t.transform.position.y : p.y;
        }

        void Music(Player.NetworkPlayer who, float dt)
        {
            if (!music) return;
            bool on = Playing;
            bool forMe = who != null && who.isLocalPlayer;
            float target = on ? (forMe ? earVolume : normalVolume) : 0f;
            if (on && !music.isPlaying) { music.volume = 0f; music.Play(); }
            music.volume = Mathf.MoveTowards(music.volume, target, dt * (forMe ? 1.2f : 0.6f));
            music.spatialBlend = Mathf.MoveTowards(music.spatialBlend, forMe ? 0.2f : 1f, dt * 2f);
            if (!on && music.isPlaying && music.volume <= 0.001f) music.Stop();
        }

        // ------------------------------------------------------------------ body animation (everyone)

        static void Turn(Transform bone, Vector3 axis, float degrees)
        {
            if (bone && Mathf.Abs(degrees) > 0.001f) bone.rotation = Quaternion.AngleAxis(degrees, axis) * bone.rotation;
        }

        void LateUpdate()
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Vector3 delta = transform.position - lastPos; delta.y = 0f;
            lastPos = transform.position;
            speed = Mathf.Lerp(speed, Mathf.Min(delta.magnitude / dt, 4f), 1f - Mathf.Exp(-10f * dt));
            play = Mathf.MoveTowards(play, Playing ? 1f : 0f, dt * 2f);
            ear = Mathf.MoveTowards(ear, EarTarget() != null && speed < 0.3f ? 1f : 0f, dt * 2f);
            PushUI();
            if (!rigged) return;

            for (int i = 0; i < bones.Length; i++) if (bones[i]) bones[i].localRotation = rest[i];

            Vector3 R = transform.right, F = transform.forward;
            float k = Mathf.Clamp01(speed / Mathf.Max(walkSpeed, 0.1f));
            phase += speed * stepsPerMetre * Mathf.PI * dt;
            if (k < 0.05f) phase = Mathf.MoveTowards(phase % Mathf.PI, 0f, dt * 3f);
            float swing = Mathf.Sin(phase);

            float t = Time.time;
            float beat = t * bpm / 60f * Mathf.PI * 2f;
            float stand = 1f - k;

            // Torso: sways to the music (side to side on the bar, nods on the beat), leans in for the ear.
            Turn(hips, F, -Mathf.Sin(beat * 0.5f) * 3f * play * stand);
            Turn(spine, R, (Mathf.Sin(beat) * 0.5f + 0.5f) * 4f * play + 9f * ear + Mathf.Sin(t * 1.7f) * 1f);
            Turn(chest, F, Mathf.Sin(beat * 0.5f) * 5f * play);
            Turn(neck, F, Mathf.Sin(beat * 0.5f + 0.5f) * 2f * play);
            Turn(head, R, -Mathf.Sin(beat) * 2.5f * play);
            Turn(head, F, Mathf.Sin(beat * 0.5f + 0.9f) * 3f * play);

            // Legs: walking stride; standing, a small knee bounce on the beat.
            float bounce = Mathf.Abs(Mathf.Sin(beat * 0.5f)) * play * stand;
            Turn(thighL, R, -swing * strideDegrees * k - bounce * 4f);
            Turn(thighR, R, swing * strideDegrees * k - bounce * 4f);
            Turn(shinL, R, Mathf.Max(0f, Mathf.Sin(phase - 1.1f)) * 30f * k + bounce * 8f);
            Turn(shinR, R, Mathf.Max(0f, -Mathf.Sin(phase - 1.1f)) * 30f * k + bounce * 8f);

            if (model) model.localPosition = modelRest + Vector3.up * (Mathf.Abs(swing) * 0.03f * k - bounce * 0.012f);
        }

        // ------------------------------------------------------------------ ear note for the listener

        /// <summary>The "playing in your ear" note in the scene UI (GameUI canvas).</summary>
        void PushUI()
        {
            var ui = GameUI.Instance;
            if (ui == null || ui.earNote == null) return;
            var who = EarTarget();
            bool mine = who != null && who.isLocalPlayer && speed < 0.3f;
            if (mine)
            {
                GameUI.Show(ui.earNote.root, true);
                GameUI.Set(ui.earNote.sub, $"{Mathf.CeilToInt(Mathf.Max(0f, (float)(earUntil - Now)))} s · click him to stop");
                shownNote = true;
            }
            else if (shownNote) { GameUI.Show(ui.earNote.root, false); shownNote = false; }
        }

        bool shownNote;

        void OnGUI()
        {
            if (GameUI.Instance != null) return;
            var who = EarTarget();
            if (who == null || !who.isLocalPlayer || speed > 0.3f) return;
            float w = Screen.width;
            float left = Mathf.Max(0f, (float)(earUntil - Now));
            var r = new Rect(w / 2 - 170, 24, 340, 58);
            WineUI.Panel(r, 0.96f);
            WineUI.Text(new Rect(r.x + 40, r.y + 8, r.width - 60, 24), "♪  He's playing in your ear!  ♫", WineUI.Wine, 16, FontStyle.Bold, TextAnchor.MiddleCenter);
            WineUI.Text(new Rect(r.x + 40, r.y + 30, r.width - 60, 20), $"{Mathf.CeilToInt(left)} s · click him to stop", WineUI.InkSoft, 12, FontStyle.Normal, TextAnchor.MiddleCenter);
        }
    }
}
