using UnityEngine;
using Vineyard.Winery;

namespace Vineyard.NPC
{
    /// <summary>
    /// What the villagers' drinking looks like (every client, from the synced <see cref="Act"/> and litres):
    ///  * drunk: the body sways, walking hops now and then, bubbles rise over the head (more the drunker),
    ///    and from "very drunk" on stars circle it;
    ///  * poses: a clay cup to the mouth at the tap, dancing with the arms up, peeing (a little yellow arc), swimming
    ///    (sunk to the shoulders, crawl strokes), eating a bunch of grapes, lying flat when passed out.
    /// Only villagers within <see cref="FxDistance"/> of the camera get particles; nothing is created for sober ones.
    /// </summary>
    public partial class Villager
    {
        const float FxDistance = 45f;
        const float SwimDepth = 1.15f;

        Quaternion modelRestRot = Quaternion.identity;
        Vector3 armLDown, armRDown;          // shoulder → hand, in the arm's rest rotation frame
        Renderer handLR, handRR;             // HandL / HandR meshes (children of the arms): where the hands really are
        ParticleSystem splash;
        float snackShown;
        Vector3 snackScale = Vector3.one;
        float poseW, swimShown, hopStart = -9f, nextHop;
        GameObject cup, snack;
        LineRenderer pee;
        VillagerPuddle puddle;
        double puddleFor = -1;
        ParticleSystem bubbles, stars;

        static Material bubbleMat, starMat, peeMat;
        static Camera fxCam;
        static int fxCamFrame = -1;

        void InitFx()
        {
            if (model) modelRestRot = model.localRotation;
            handLR = HandRenderer(armL, "HandL");
            handRR = HandRenderer(armR, "HandR");
            armLDown = ArmDown(armL, handLR);
            armRDown = ArmDown(armR, handRR);
        }

        static Renderer HandRenderer(Transform arm, string name)
        {
            if (!arm) return null;
            foreach (var t in arm.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t.GetComponent<Renderer>();
            return null;
        }

        static Vector3 ArmDown(Transform arm, Renderer hand)
        {
            if (!arm) return Vector3.down * 0.3f;
            if (hand != null)
            {
                Vector3 h = hand.bounds.center - arm.position;
                if (h.sqrMagnitude > 1e-4f) return Quaternion.Inverse(arm.rotation) * h;
            }
            var rs = arm.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return Quaternion.Inverse(arm.rotation) * Vector3.down * 0.3f;
            var b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            Vector3 d = (b.center - arm.position) * 1.9f;   // the middle of the arm, doubled: about the hand
            if (d.sqrMagnitude < 1e-4f) d = Vector3.down * 0.55f;
            return Quaternion.Inverse(arm.rotation) * d;
        }

        /// <summary>Points the arm (from its rest pose) along <paramref name="worldDir"/>, blended by <paramref name="w"/>.</summary>
        static void AimArm(Transform arm, Quaternion restLocal, Vector3 down, Vector3 worldDir, float w)
        {
            if (!arm || w <= 0.001f) return;
            Quaternion parent = arm.parent ? arm.parent.rotation : Quaternion.identity;
            Quaternion restWorld = parent * restLocal;
            Quaternion target = Quaternion.FromToRotation(restWorld * down, worldDir) * restWorld;
            arm.localRotation = Quaternion.Slerp(arm.localRotation, Quaternion.Inverse(parent) * target, w);
        }

        /// <summary>Where the right hand is (its mesh, after the pose of this frame).</summary>
        Vector3 HandR => handRR ? handRR.bounds.center : armR ? armR.position + armR.rotation * armRDown : transform.position + Vector3.up;

        /// <summary>
        /// The camera the local player looks through. Not Camera.main: the player camera has no MainCamera tag and the
        /// scene camera is switched off in play, so Camera.main is null and nothing would count as "near".
        /// </summary>
        static Camera FxCamera
        {
            get
            {
                if (fxCamFrame != Time.frameCount)
                {
                    fxCamFrame = Time.frameCount;
                    var lp = Vineyard.Player.NetworkPlayer.Local;
                    fxCam = lp != null && lp.playerCamera != null && lp.playerCamera.enabled ? lp.playerCamera : Camera.main;
                }
                return fxCam;
            }
        }

        void AnimateActivity(float dt)
        {
            if (!model) return;
            var a = Act;
            float lvl = DrunkLevel;
            Traits();
            float t = Time.time + phase01 * 40f;
            var cam = FxCamera;
            bool near = cam != null && (cam.transform.position - transform.position).sqrMagnitude < FxDistance * FxDistance;

            // Sway: the drunker, the more.
            Quaternion rot = modelRestRot * Quaternion.Euler(Mathf.Sin(t * 0.8f) * 4f * lvl, 0f, (Mathf.Sin(t * 1.3f) * 9f + Mathf.Sin(t * 2.9f) * 3f) * lvl);
            Vector3 offset = Vector3.zero;

            // Hops now and then while walking about.
            float now = Time.time;
            if (lvl > 0.4f && (a == VillagerAct.Wander || a == VillagerAct.Run) && now > nextHop)
            {
                if (nextHop > 0f) hopStart = now;
                nextHop = now + Random.Range(2f, 6f) / lvl;
            }
            float hk = (now - hopStart) / 0.45f;
            if (hk >= 0f && hk < 1f) offset.y += Mathf.Sin(hk * Mathf.PI) * 0.35f;

            Vector3 fwd = transform.forward, right = transform.right, up = Vector3.up;
            bool armsPosed = true;
            Vector3 dirL = Vector3.down, dirR = Vector3.down;
            switch (a)
            {
                case VillagerAct.Drinking:
                {
                    // Cup to the mouth, down a little, up again.
                    float sip = 0.5f + 0.5f * Mathf.Sin(t * 1.6f);
                    dirR = Vector3.Slerp(fwd * 0.8f - up * 0.3f, fwd * 0.45f + up * 0.9f, sip).normalized;
                    dirL = (fwd * 0.2f - up).normalized;
                    if (head) head.localRotation = headRest * Quaternion.Euler(-18f * sip, 0f, 0f);
                    break;
                }
                case VillagerAct.Dance:
                {
                    rot = modelRestRot * Quaternion.Euler(0f, Mathf.Sin(t * 2.2f) * 55f, Mathf.Sin(t * 4.4f) * 9f);
                    offset.y += Mathf.Abs(Mathf.Sin(t * 4.4f)) * 0.13f;
                    float wave = Mathf.Sin(t * 4.4f);
                    dirL = (up - right * (0.55f + 0.25f * wave) + fwd * 0.15f).normalized;
                    dirR = (up + right * (0.55f - 0.25f * wave) + fwd * 0.15f).normalized;
                    break;
                }
                case VillagerAct.Pee:
                case VillagerAct.PeeOnVine:
                    rot = modelRestRot * Quaternion.Euler(-7f, 0f, Mathf.Sin(t * 1.1f) * 4f * lvl);
                    dirL = dirR = (fwd * 0.75f - up * 0.65f).normalized;
                    break;
                case VillagerAct.EatGrape:
                {
                    float bite = 0.5f + 0.5f * Mathf.Sin(t * 2.4f);
                    dirR = Vector3.Slerp(fwd * 0.7f - up * 0.2f, fwd * 0.4f + up * 0.9f, bite).normalized;
                    dirL = (fwd * 0.2f - up).normalized;
                    break;
                }
                case VillagerAct.Swim:
                {
                    // Crawl: the arms go round, half a turn apart; the legs kick.
                    dirL = Quaternion.AngleAxis(t * 190f, right) * fwd;
                    dirR = Quaternion.AngleAxis(t * 190f + 180f, right) * fwd;
                    rot = modelRestRot * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.6f) * 8f);
                    if (legL) legL.localRotation = legLRest * Quaternion.Euler(Mathf.Sin(t * 7f) * 22f, 0f, 0f);
                    if (legR) legR.localRotation = legRRest * Quaternion.Euler(-Mathf.Sin(t * 7f) * 22f, 0f, 0f);
                    break;
                }
                case VillagerAct.PassedOut:
                    // Flat on the back (the model's pivot is at the feet), arms out.
                    rot = modelRestRot * Quaternion.Euler(-86f, 0f, 0f);
                    offset.y += 0.18f;
                    dirL = (-right + fwd * 0.3f).normalized;
                    dirR = (right + fwd * 0.3f).normalized;
                    break;
                default:
                    // Tripping, spinning, the butterfly, hugs (Villager.Antics.cs).
                    armsPosed = AnticPose(a, t, dt, ref rot, ref offset, ref dirL, ref dirR);
                    if (GuardPose(a, t, ref rot, ref dirL, ref dirR)) armsPosed = true;   // hit / fleeing (Villager.Guard.cs)
                    if (BarPose(a, t, ref rot, ref offset, ref dirL, ref dirR)) armsPosed = true;   // the meyhane (Villager.Bar.cs)
                    break;
            }
            offset.y += HiccupLift();

            poseW = Mathf.MoveTowards(poseW, armsPosed ? 1f : 0f, dt * 4f);
            AimArm(armL, armLRest, armLDown, dirL, poseW);
            AimArm(armR, armRRest, armRDown, dirR, poseW);

            swimShown = Mathf.MoveTowards(swimShown, a == VillagerAct.Swim ? 1f : 0f, dt * 0.9f);
            model.localRotation = rot;
            model.localPosition += offset + Vector3.down * (SwimDepth * Mathf.SmoothStep(0f, 1f, swimShown));

            // Things in hand.
            Show(ref cup, a == VillagerAct.Drinking || BarDrinkingNow || ServingBehindBar, MakeCup);
            if (cup) cup.transform.SetPositionAndRotation(HandR + fwd * 0.04f, Quaternion.LookRotation(fwd) * Quaternion.Euler(-25f, 0f, 0f));
            // The bunch gets smaller bite by bite.
            bool eating = a == VillagerAct.EatGrape;
            if (eating && (snack == null || !snack.activeSelf)) snackShown = 1f;
            Show(ref snack, eating, MakeSnack);
            if (snack && eating)
            {
                snackShown = Mathf.MoveTowards(snackShown, 0.35f, dt * 0.09f);
                snack.transform.SetPositionAndRotation(HandR + Vector3.down * 0.06f + fwd * 0.03f, Quaternion.LookRotation(fwd));
                snack.transform.localScale = snackScale * snackShown;
            }

            UpdatePee(near && (a == VillagerAct.Pee || a == VillagerAct.PeeOnVine), t);
            UpdateButterfly(a == VillagerAct.Butterfly, t);
            UpdateParticles(near, lvl, a);
        }

        // ------------------------------------------------------------------ props

        void Show(ref GameObject go, bool on, System.Func<GameObject> make)
        {
            if (on && go == null) go = make();
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        GameObject MakeCup()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "Cup (runtime)";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localScale = new Vector3(0.09f, 0.06f, 0.09f);
            // The villager's own shader, in clay colour (shared by all cups).
            var r = go.GetComponent<Renderer>();
            var clay = TemplateMaterial(new Color(0.62f, 0.33f, 0.2f));
            if (clay != null) r.sharedMaterial = clay;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        /// <summary>
        /// The vines' own grape bunch (Assets/GrapeBunch.fbx, <see cref="grapeBunch"/>; else a copy of a vine's bunch),
        /// at the size it has on the vine.
        /// </summary>
        GameObject MakeSnack()
        {
            GameObject go = null;
            if (grapeBunch != null)
            {
                go = Instantiate(grapeBunch, transform);
                snackScale = grapeBunch.transform.localScale;
                // Same size as on the vines.
                foreach (var vc in VineyardController.All)
                    if (vc != null && vc.vines != null && vc.vines.Length > 0 && vc.vines[0] && vc.vines[0].bunches.Length > 0 && vc.vines[0].bunches[0])
                    {
                        var p = vc.vines[0].bunches[0].parent;
                        if (p) snackScale = Vector3.Scale(snackScale, p.lossyScale);
                        break;
                    }
            }
            else
                foreach (var vc in VineyardController.All)
                {
                    if (go != null) break;
                    if (vc == null || vc.vines == null) continue;
                    foreach (var v in vc.vines)
                        if (v && (go = v.CopyBunch()) != null) { snackScale = go.transform.localScale; go.transform.SetParent(transform, true); break; }
                }
            if (go != null)
            {
                go.name = "Snack (runtime)";
                go.SetActive(true);
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { r.enabled = true; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }
                return go;
            }
            return MakeSphereBunch();
        }

        /// <summary>Last resort when no grape model can be found: little spheres.</summary>
        GameObject MakeSphereBunch()
        {
            snackScale = Vector3.one;
            var root = new GameObject("Snack (runtime)");
            root.transform.SetParent(transform, false);
            var grape = TemplateMaterial(new Color(0.42f, 0.13f, 0.52f));
            var stem = TemplateMaterial(new Color(0.35f, 0.45f, 0.2f));
            // Rows of 4, 3, 2, 1 grapes hanging down from a stem.
            int[] rows = { 4, 3, 3, 2, 1 };
            for (int r = 0; r < rows.Length; r++)
                for (int i = 0; i < rows[r]; i++)
                {
                    float a = (i / (float)rows[r]) * Mathf.PI * 2f + r * 0.7f, rad = rows[r] > 1 ? 0.028f + 0.004f * rows[r] : 0f;
                    Part(root.transform, PrimitiveType.Sphere, new Vector3(Mathf.Cos(a) * rad, -r * 0.03f, Mathf.Sin(a) * rad), Vector3.one * 0.036f, grape);
                }
            Part(root.transform, PrimitiveType.Cylinder, new Vector3(0f, 0.035f, 0f), new Vector3(0.008f, 0.025f, 0.008f), stem);
            return root;
        }

        static void Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (m != null) r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>The villager's own (lit) shader in another colour, shared by every villager.</summary>
        Material TemplateMaterial(Color c)
        {
            if (tints != null) foreach (var tt in tints) if (tt.renderer && tt.renderer.sharedMaterial) return Tinted(tt.renderer.sharedMaterial, c);
            return null;
        }

        void UpdatePee(bool on, float t)
        {
            if (!on)
            {
                if (pee) pee.enabled = false;
                if (splash) { var e0 = splash.emission; e0.rateOverTime = 0f; }
                return;
            }
            if (pee == null)
            {
                var go = new GameObject("Pee (runtime)");
                go.transform.SetParent(transform, false);
                pee = go.AddComponent<LineRenderer>();
                pee.positionCount = 10;
                pee.useWorldSpace = true;
                pee.widthMultiplier = 0.032f;
                pee.widthCurve = new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(1f, 1.2f));
                pee.alignment = LineAlignment.View;
                pee.numCapVertices = 2;
                pee.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                pee.receiveShadows = false;
                peeMat ??= SpriteMaterial(null, new Color(1f, 0.88f, 0.25f, 0.85f));
                pee.sharedMaterial = peeMat;
            }
            pee.enabled = true;
            float s = model ? model.localScale.y : 1f;
            Vector3 fwd = transform.forward;
            Vector3 p0 = transform.position + Vector3.up * (0.86f * s) + fwd * 0.16f;
            Vector3 p2 = transform.position + fwd * (0.85f + 0.08f * Mathf.Sin(t * 3f)) + transform.right * (Mathf.Sin(t * 9f) * 0.05f);
            Vector3 c = p0 + fwd * 0.5f + Vector3.up * 0.12f;
            for (int i = 0; i < 10; i++)
            {
                float k = i / 9f, u = 1f - k;
                pee.SetPosition(i, u * u * p0 + 2f * u * k * c + k * k * p2);
            }
            // Drops splashing where it lands.
            if (splash == null)
            {
                splash = MakeParticles("Splash (runtime)", peeMat, false);
                var m = splash.main;
                m.startLifetime = 0.45f;
                m.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
                m.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.035f);
                m.gravityModifier = 1.5f;
                m.maxParticles = 30;
                var sh = splash.shape;
                sh.shapeType = ParticleSystemShapeType.Cone;
                sh.angle = 35f;
                sh.radius = 0.02f;
                sh.rotation = new Vector3(-90f, 0f, 0f);   // upwards
            }
            splash.transform.position = p2 + Vector3.up * 0.02f;
            var se = splash.emission;
            se.rateOverTime = 40f;

            // One puddle per go (not on a vine: that one withers instead), growing while he goes.
            if (Act == VillagerAct.Pee)
            {
                if (puddleFor != actSince)
                {
                    puddleFor = actSince;
                    Vector3 n = Vector3.up, at = p2;
                    if (Physics.Raycast(p2 + Vector3.up * 0.6f, Vector3.down, out var hit, 1.5f, ~(1 << 2), QueryTriggerInteraction.Ignore))
                    {
                        at = hit.point;
                        n = hit.normal;
                    }
                    puddle = VillagerPuddle.Spawn(at, n);
                }
                if (puddle) puddle.Grow(Time.deltaTime / 5f);
            }
        }

        // ------------------------------------------------------------------ particles over the head

        void UpdateParticles(bool near, float lvl, VillagerAct a)
        {
            bool want = near && (lvl > 0.08f || a == VillagerAct.PassedOut);
            if (!want && bubbles == null) return;
            Vector3 top = head ? head.position + Vector3.up * 0.32f : transform.position + Vector3.up * 2f;

            if (bubbles == null)
            {
                bubbleMat ??= SpriteMaterial("Bubble", new Color(1f, 0.75f, 0.85f, 0.9f));
                starMat ??= SpriteMaterial("IconStar", new Color(1f, 0.92f, 0.45f, 1f));
                bubbles = MakeParticles("Bubbles (runtime)", bubbleMat, false);
                stars = MakeParticles("Stars (runtime)", starMat, true);
            }
            bubbles.transform.position = top;
            stars.transform.position = top + Vector3.up * 0.05f;
            var be = bubbles.emission;
            be.rateOverTime = want && a != VillagerAct.Swim ? 0.5f + 3.5f * lvl : 0f;
            var se = stars.emission;
            se.rateOverTime = want && (lvl > 0.7f || a == VillagerAct.PassedOut) ? 5f : 0f;
        }

        ParticleSystem MakeParticles(string name, Material mat, bool orbit)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.loop = true;
            m.playOnAwake = false;
            m.maxParticles = orbit ? 8 : 16;
            m.startLifetime = orbit ? 1.3f : 1.7f;
            m.startSpeed = orbit ? 0f : 0.35f;
            m.startSize = orbit ? new ParticleSystem.MinMaxCurve(0.13f, 0.18f) : new ParticleSystem.MinMaxCurve(0.09f, 0.17f);
            m.simulationSpace = orbit ? ParticleSystemSimulationSpace.Local : ParticleSystemSimulationSpace.World;
            m.gravityModifier = orbit ? 0f : -0.03f;
            var sh = ps.shape;
            sh.shapeType = orbit ? ParticleSystemShapeType.Circle : ParticleSystemShapeType.Sphere;
            sh.radius = orbit ? 0.28f : 0.1f;
            if (orbit)
            {
                sh.rotation = new Vector3(90f, 0f, 0f);       // circle lying flat around the head
                sh.radiusThickness = 0f;
                var v = ps.velocityOverLifetime;
                v.enabled = true;
                v.space = ParticleSystemSimulationSpace.Local;
                v.orbitalY = 3.2f;
                v.x = v.y = v.z = 0f;
            }
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var e = ps.emission;
            e.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        /// <summary>Unlit, alpha-blended (Sprites/Default) with a picture from Resources/UI/Wine, or plain white.</summary>
        static Material SpriteMaterial(string texture, Color c)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;
            var m = new Material(shader) { name = $"VillagerFx_{texture ?? "Plain"} (runtime)", color = c };
            if (texture != null)
            {
                var tex = Resources.Load<Texture2D>("UI/Wine/" + texture);
                if (tex) m.mainTexture = tex;
            }
            return m;
        }

        // ------------------------------------------------------------------ what the hover tag says

        /// <summary>What the villager is doing, for the tag over its head; null while just wandering.</summary>
        public string ActText => Act switch
        {
            VillagerAct.ToTap => "Off for a drink",
            VillagerAct.Drinking => "Drinking",
            VillagerAct.Run => "Running around",
            VillagerAct.Dance => "Dancing",
            VillagerAct.Pee => "Peeing",
            VillagerAct.ToWater => "Off for a swim",
            VillagerAct.Swim => "Swimming in the stream",
            VillagerAct.ToVine => "Heading for your vines!",
            VillagerAct.EatGrape => "Eating your grapes!",
            VillagerAct.PeeOnVine => "Peeing on your vine!",
            VillagerAct.PassedOut => "Passed out",
            VillagerAct.Stumble => "Tripped over nothing",
            VillagerAct.Spin => "Spinning",
            VillagerAct.Butterfly => "Chasing a butterfly",
            VillagerAct.Hug => "Looking for a hug",
            VillagerAct.ToDance => "Off to the festival",
            VillagerAct.Ouch => "Ouch!",
            VillagerAct.Flee => "Running away!",
            VillagerAct.ToBar => "Off to the meyhane",
            VillagerAct.BarSit => "At the meyhane",
            VillagerAct.LeaveBar => "Leaving the meyhane",
            _ => null,
        };

        /// <summary>Sabotage: the tag shows it in red.</summary>
        public bool ActIsMischief => Act == VillagerAct.ToVine || Act == VillagerAct.EatGrape || Act == VillagerAct.PeeOnVine;
    }
}
