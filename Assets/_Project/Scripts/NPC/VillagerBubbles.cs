using UnityEngine;
using Vineyard.UI;

namespace Vineyard.NPC
{
    /// <summary>
    /// Speech bubbles over villagers' heads (local, IMGUI): what they just said (<see cref="Villager.Line"/>), and
    /// while nothing was said, what they are busy with (<see cref="Villager.Act"/>): a song when dancing, "Zzz" when
    /// passed out, "Wheee!" when spinning…
    /// Drawn with the kit's Bubble piece (cream card, wooden edge, tail at the bottom): the two plain stretches either
    /// side of the tail widen with the text, the rounded ends and the tail keep their shape.
    /// One instance per client, made by the first villager that starts there.
    /// </summary>
    public class VillagerBubbles : MonoBehaviour
    {
        static VillagerBubbles instance;

        const float LineSeconds = 2.8f, PopSeconds = 0.18f, FadeSeconds = 0.35f;
        const float NearDistance = 6f, FarDistance = 20f;

        public static void Ensure()
        {
            if (instance != null) return;
            var go = new GameObject("VillagerBubbles (runtime)");
            instance = go.AddComponent<VillagerBubbles>();
        }

        // ------------------------------------------------------------------ copy

        static readonly string[][] Lines =
        {
            /* None    */ new[] { "" },
            /* Cheers  */ new[] { "Şerefe!", "Ahh, lovely.", "Now that's wine!", "Şerefe, neighbours!" },
            /* Hic     */ new[] { "Hic!", "*hic* Şerefe!", "One more… hic!", "The ground is moving…" },
            /* Relief  */ new[] { "Ahh… better.", "Nobody saw that.", "Much better!" },
            /* WakeUp  */ new[] { "Where am I?", "My head…", "Who moved the ground?", "Was I asleep?" },
            /* Festival*/ new[] { "To the harvest!", "What a festival!", "Dance with me!", "Bağbozumu şenliği!", "Hey hey hey!" },
            /* Oops    */ new[] { "I'm fine! I'm fine!", "Who put the ground there?", "Meant to do that.", "The road tripped me!", "Ben iyiyim!" },
            /* Dizzy   */ new[] { "The world is spinniiing…", "Whoa… whoa…", "Two bottles? Three?", "Dünya dönüyor…" },
            /* Butterfly*/ new[] { "Butterfly! Come back!", "I'll catch you!", "Kelebek! Kelebeeek!", "Come here, little one!" },
            /* Hug     */ new[] { "I love you, kardeşim!", "Come here, my friend!", "You're the best, you know that?", "Gel bi sarılayım!" },
            /* Hugged  */ new[] { "Uh… okay?", "Do I know you?", "Abi, enough…", "Personal space!", "You smell like wine." },
            /* MustPee */ new[] { "Gotta go, gotta go!", "Acil durum!", "Where's a wall…", "Too much wine…" },
            /* NoWine  */ new[] { "No wine?!", "An empty bottle? Shame!", "Call this a winery?" },
            /* Ouch    */ new[] { "Ouch! What did I do?!", "Ay! Deli misin?!", "Hey! I was just walking!", "Ne yaptım ben?!", "I'll tell the muhtar!" },
            /* Caught  */ new[] { "Okay, okay, I'm going!", "It was only one grape!", "Kaçııın!", "I didn't see a thing!", "Ay ay ay! Tamam!" },
            /* Shooed  */ new[] { "Ouch! I'm going, I'm going!", "Hic— ow!", "No need to hit!", "Ay başım!" },
            /* Sneak   */ new[] { "Nobody's looking…", "Those grapes look tasty…", "Şşşt…", "Just one bunch…" },
            /* BarOrder*/ new[] { "Barmen! A jug over here!", "Bir sürahi şarap!", "Fill it up, usta!", "The usual, a big one!" },
        };

        static readonly string[] HugTalk = { "You're my best friend!", "I love you, man…", "Don't ever change!", "Seni çok seviyorum!" };

        static readonly string[] Songs = { "♪ La la laaa ♫", "♪ Bir kadeh daha ♫", "♪ Şarap, şarap ♫", "♪ Oh the grapes ♫" };

        static string LineText(VillagerLine line, byte variant)
        {
            int i = (int)line;
            if (i <= 0 || i >= Lines.Length) return null;
            var set = Lines[i];
            return set[variant % set.Length];
        }

        static Color LineColor(VillagerLine line) => line switch
        {
            VillagerLine.NoWine => WineUI.Bad,
            VillagerLine.Cheers => WineUI.Wine,
            VillagerLine.Festival => WineUI.Wine,
            VillagerLine.Hug => WineUI.Wine,
            VillagerLine.MustPee => WineUI.Bad,
            VillagerLine.Sneak => WineUI.Bad,
            VillagerLine.Caught => WineUI.Bad,
            _ => WineUI.Ink,
        };

        // ------------------------------------------------------------------ drawing

        GUIStyle measure;
        Camera cam;

        Camera FindCamera()
        {
            var local = Player.NetworkPlayer.Local;
            if (local != null && local.playerCamera != null && local.playerCamera.enabled) return local.playerCamera;
            return Camera.main;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.depth = 10;   // behind the HUD's own OnGUI panels
            cam = FindCamera();
            if (cam == null) return;
            measure ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = false, padding = new RectOffset(0, 0, 0, 0) };

            float now = Time.time;
            foreach (var v in Villager.All)
            {
                if (v == null || !v.isActiveAndEnabled) continue;
                Draw(v, now);
            }
        }

        void Draw(Villager v, float now)
        {
            // What to say: a fresh line wins over the mood bubble.
            string text = null;
            Color color = WineUI.Ink;
            float age = now - v.LineTime;
            float alpha = 1f, pop = 1f;
            bool bar = false;
            float barValue = 0f;
            bool showIcon = false;

            if (v.Line != VillagerLine.None && age < LineSeconds)
            {
                text = LineText(v.Line, v.LineVariant);
                color = LineColor(v.Line);
                pop = PopIn(age);
                alpha = Mathf.Clamp01((LineSeconds - age) / FadeSeconds);
            }
            else
            {
                float moodAge = v.ActAge;
                switch (v.Act)
                {
                    case VillagerAct.Dance:
                        text = Songs[(v.Seed + (int)(moodAge / 2.6f)) % Songs.Length];
                        color = WineUI.Wine;
                        pop = PopIn(moodAge) * (1f + Mathf.Sin(now * 6f) * 0.03f);
                        break;
                    case VillagerAct.PassedOut:
                        if (moodAge < 1.2f) return;   // let him hit the ground first
                        int z = 1 + (int)(now * 1.6f) % 3;
                        text = "Z" + new string('z', z) + "…";
                        color = WineUI.InkSoft;
                        pop = PopIn(moodAge - 1.2f);
                        break;
                    case VillagerAct.Spin:
                        text = moodAge < 2.2f ? "Wheeee!" : "Wheeeeeeee!";
                        color = WineUI.Wine;
                        pop = PopIn(moodAge);
                        break;
                    case VillagerAct.Stumble:
                        if (moodAge > 0.9f) return;
                        text = "Whoa—!";
                        pop = PopIn(moodAge);
                        break;
                    case VillagerAct.Hug:
                        if (!v.ActThere) return;
                        text = HugTalk[(v.Seed + (int)(moodAge / 2.2f)) % HugTalk.Length];
                        color = WineUI.Wine;
                        pop = PopIn(moodAge) * (1f + Mathf.Sin(now * 5f) * 0.03f);
                        break;
                    case VillagerAct.ToVine:
                        // A thief on his way: the bubble gives him away.
                        if (moodAge < 1.5f) return;
                        text = (int)(now / 2.2f) % 2 == 0 ? "Heh heh…" : "Psst…";
                        color = WineUI.Bad;
                        pop = PopIn(moodAge - 1.5f);
                        break;
                    case VillagerAct.EatGrape:
                        text = (int)(now / 1.6f) % 2 == 0 ? "Nom nom…" : "Free grapes!";
                        color = WineUI.Bad;
                        pop = PopIn(moodAge);
                        break;
                    case VillagerAct.PeeOnVine:
                        text = "Heh heh…";
                        color = WineUI.Bad;
                        pop = PopIn(moodAge);
                        break;
                    case VillagerAct.BarSit:
                    {
                        var bc = Vineyard.Bar.BarController.Instance;
                        if (bc == null || v.BarSeatIndex < 0) return;
                        var seat = bc.Seat(v.BarSeatIndex);
                        if (seat.State == Vineyard.Bar.BarSeatState.Waiting)
                        {
                            // His order, and how long he will still wait for it.
                            text = $"{seat.litres} L wine, please!";
                            color = WineUI.Wine;
                            bar = true;
                            barValue = bc.PatienceLeft(v.BarSeatIndex);
                        }
                        else if (seat.State == Vineyard.Bar.BarSeatState.Serving)
                        {
                            text = $"My {seat.litres} L is coming…";
                            bar = true;
                            barValue = bc.ServeProgress(v.BarSeatIndex);
                        }
                        else if (seat.State == Vineyard.Bar.BarSeatState.Drinking)
                        {
                            text = Songs[(v.Seed + (int)(moodAge / 2.6f)) % Songs.Length];
                            color = WineUI.Wine;
                        }
                        else return;
                        pop = PopIn(moodAge);
                        break;
                    }
                    case VillagerAct.Wander:
                    {
                        // The bartender while he makes an order.
                        var bc = Vineyard.Bar.BarController.Instance;
                        if (bc == null || bc.bartender != v || bc.ServingSeat < 0) return;
                        text = $"{bc.Seat(bc.ServingSeat).litres} L coming up!";
                        bar = true;
                        barValue = bc.ServeProgress(bc.ServingSeat);
                        break;
                    }
                    case VillagerAct.Flee:
                        text = (int)(now / 1.4f) % 2 == 0 ? "Help!" : "Imdaaat!";
                        pop = PopIn(moodAge);
                        break;
                    case VillagerAct.Pee:
                        text = (int)(now / 1.8f) % 2 == 0 ? "Don't look!" : "Ahhh…";
                        color = WineUI.InkSoft;
                        pop = PopIn(moodAge);
                        break;
                }
            }
            if (string.IsNullOrEmpty(text)) return;

            // Above the head (lower when lying down), only in front of the camera and in plain sight.
            // Lying down: on his back (head behind his feet) or on his face after a trip (head in front).
            bool lying = v.Act == VillagerAct.PassedOut || (v.Act == VillagerAct.Stumble && v.ActAge > 0.3f);
            float headSide = v.Act == VillagerAct.Stumble ? 0.8f : -0.8f;
            Vector3 head = v.transform.position + Vector3.up * (lying ? 0.75f : 2.15f) + (lying ? v.transform.forward * headSide : Vector3.zero);
            Vector3 eye = cam.transform.position;
            float dist = Vector3.Distance(eye, head);
            if (dist > FarDistance) return;
            Vector3 sp = cam.WorldToScreenPoint(head);
            if (sp.z <= 0.1f) return;
            if (Physics.Linecast(eye, head, out var hit, ~(1 << 2), QueryTriggerInteraction.Ignore) && hit.distance < dist - 0.6f) return;

            alpha *= Mathf.Clamp01((FarDistance - dist) / 4f);
            if (alpha <= 0.01f) return;
            float k = WineUI.Scale * Mathf.Lerp(1f, 0.72f, Mathf.InverseLerp(NearDistance, FarDistance, dist)) * pop;
            if (k <= 0.05f) return;

            int fontSize = Mathf.Max(9, Mathf.RoundToInt(17f * k));
            measure.fontSize = fontSize;
            float textW = measure.CalcSize(new GUIContent(text)).x;
            float iconW = showIcon ? 16f * k : 0f;
            float h = 64f * k * (bar ? 1.12f : 1f);
            float w = Mathf.Max(96f * k, textW + iconW + (showIcon ? 6f * k : 0f) + 34f * k);
            float x = sp.x - w * 0.5f, y = Screen.height - sp.y - h;
            var r = new Rect(Mathf.Round(x), Mathf.Round(y), Mathf.Round(w), Mathf.Round(h));

            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            DrawBubble(r, k);

            // Body: the bubble's top 80 %; the tail takes the rest.
            float bodyH = h * 0.78f;
            float lineH = bar ? bodyH * 0.58f : bodyH;
            float cx = r.x + (r.width - (textW + iconW + (showIcon ? 6f * k : 0f))) * 0.5f;
            if (showIcon)
            {
                WineUI.Icon(new Rect(cx, r.y + (lineH - 22f * k) * 0.5f + 3f * k, iconW, 22f * k), "IconBottle");
                cx += iconW + 6f * k;
            }
            var c = color;   // WineUI.Text multiplies by GUI.color (already faded)
            WineUI.Text(new Rect(cx, r.y + 2f * k, textW + 4f, lineH), text, c, fontSize, FontStyle.Bold, TextAnchor.MiddleLeft);
            if (bar)
            {
                var br = new Rect(r.x + 16f * k, r.y + lineH + 1f * k, r.width - 32f * k, 9f * k);
                // Burgundy while there is time, the warning red when it is about to run out.
                WineUI.Bar(br, barValue, true, barValue < 0.3f ? new Color(1f, 0.7f, 0.6f) : (Color?)null);
            }
            GUI.color = old;
        }

        /// <summary>Quick overshoot pop (0 → 1.08 → 1) over the first moments of a bubble.</summary>
        static float PopIn(float age)
        {
            if (age <= 0f) return 0f;
            if (age >= PopSeconds * 1.8f) return 1f;
            float t = age / PopSeconds;
            if (t < 1f) return Mathf.Lerp(0.6f, 1.08f, 1f - (1f - t) * (1f - t));
            return Mathf.Lerp(1.08f, 1f, (t - 1f) / 0.8f);
        }

        // Source columns of the 132 × 64 Bubble piece: rounded end | plain | tail | plain | rounded end.
        const float SrcW = 132f, SrcH = 64f, Cap = 18f, TailL = 50f, TailR = 82f;

        static void DrawBubble(Rect r, float k)
        {
            var tex = WineUI.Get("Bubble");
            if (tex == null)
            {
                WineUI.Card(r);
                return;
            }
            float cap = Cap * k, tail = (TailR - TailL) * k;
            float stretch = Mathf.Max(0f, (r.width - 2f * cap - tail) * 0.5f);
            float x = r.x;
            Piece(tex, new Rect(x, r.y, cap, r.height), 0f, Cap); x += cap;
            Piece(tex, new Rect(x, r.y, stretch, r.height), Cap, TailL); x += stretch;
            Piece(tex, new Rect(x, r.y, tail, r.height), TailL, TailR); x += tail;
            Piece(tex, new Rect(x, r.y, stretch, r.height), TailR, SrcW - Cap); x += stretch;
            Piece(tex, new Rect(x, r.y, cap, r.height), SrcW - Cap, SrcW);
        }

        static void Piece(Texture tex, Rect dst, float u0, float u1)
        {
            if (dst.width <= 0.5f) return;
            GUI.DrawTextureWithTexCoords(dst, tex, new Rect(u0 / SrcW, 0f, (u1 - u0) / SrcW, 1f), true);
        }
    }
}
