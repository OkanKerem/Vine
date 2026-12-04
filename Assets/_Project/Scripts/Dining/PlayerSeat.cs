using Mirror;
using UnityEngine;
using UnityEngine.InputSystem;
using Vineyard.Player;

namespace Vineyard.Dining
{
    /// <summary>
    /// Sitting on a <see cref="DinnerTable"/> chair. The seat (table + index) is owned by the host and synced; while it
    /// is set <see cref="PlayerMotor"/> pins the player to the chair (host and predicting owner alike), the camera drops
    /// to sitting height and other players see the body lowered. [Space] or clicking the chair again stands up.
    /// </summary>
    public class PlayerSeat : NetworkBehaviour
    {
        [Tooltip("How much lower the eyes and the body are while sitting (m).")]
        public float sitDrop = 0.45f;
        [Tooltip("Pitch of the view when sitting down (looking at the table).")]
        public float sitPitch = 20f;

        [SyncVar] NetworkIdentity tableIdentity;
        [SyncVar(hook = nameof(OnSeatChanged))] int seatIndex = -1;

        NetworkIdentity cachedFor;
        DinnerTable cachedTable;

        public DinnerTable Table
        {
            get
            {
                if (cachedFor != tableIdentity)
                {
                    cachedFor = tableIdentity;
                    cachedTable = tableIdentity ? tableIdentity.GetComponent<DinnerTable>() : null;
                }
                return cachedTable;
            }
        }

        public int SeatIndex => seatIndex;
        public bool IsSeated => seatIndex >= 0 && Table != null && Table.HasSeat(seatIndex);
        public Vector3 SeatPosition => IsSeated ? Table.SeatPosition(seatIndex) : transform.position;

        NetworkPlayer player;
        PlayerMotor motor;
        Vector3 camRest;
        Transform[] body;
        Vector3[] bodyRest;
        float sit;
        double lastRequest;
        GUIStyle hintStyle;

        void Awake()
        {
            player = GetComponent<NetworkPlayer>();
            motor = GetComponent<PlayerMotor>();
            if (player && player.cameraRoot) camRest = player.cameraRoot.localPosition;
            var list = new System.Collections.Generic.List<Transform>();
            if (player && player.bodyRenderers != null)
                foreach (var r in player.bodyRenderers)
                    if (r && r.transform != transform && !list.Contains(r.transform)) list.Add(r.transform);
            body = list.ToArray();
            bodyRest = new Vector3[body.Length];
            for (int i = 0; i < body.Length; i++) bodyRest[i] = body[i].localPosition;
        }

        // ------------------------------------------------------------------ host

        [Server]
        public void ServerSit(DinnerTable table, int index)
        {
            tableIdentity = table.netIdentity;
            seatIndex = index;
            if (motor) motor.Teleport(table.SeatPosition(index));
        }

        [Server]
        public void ServerStand()
        {
            var table = Table;
            int i = seatIndex;
            tableIdentity = null;
            seatIndex = -1;
            if (table == null || !table.HasSeat(i)) return;
            table.ServerFree(i, netId);
            if (motor) motor.Teleport(table.StandPosition(i));
        }

        public override void OnStopServer()
        {
            var table = Table;
            if (table != null && seatIndex >= 0) table.ServerFree(seatIndex, netId);
        }

        [Command]
        void CmdStand()
        {
            if (NetworkTime.time - lastRequest < 0.3) return;
            lastRequest = NetworkTime.time;
            if (IsSeated) ServerStand();
        }

        // ------------------------------------------------------------------ everyone

        void OnSeatChanged(int _, int now)
        {
            // Sitting down: the owner looks at the table.
            if (isLocalPlayer && now >= 0 && Table != null && Table.HasSeat(now) && player)
                player.SetLook(Table.SeatYaw(now), sitPitch);
        }

        void Update()
        {
            if (!isLocalPlayer || !IsSeated) return;
            var kb = Keyboard.current;
            bool input = Cursor.lockState == CursorLockMode.Locked && !Vineyard.UI.UiFocus.Frozen && !Vineyard.UI.UiFocus.Modal;
            if (input && kb != null && kb.spaceKey.wasPressedThisFrame) CmdStand();
        }

        void LateUpdate()
        {
            sit = Mathf.MoveTowards(sit, IsSeated ? 1f : 0f, Time.deltaTime * 3.5f);
            float k = Mathf.SmoothStep(0f, 1f, sit);
            if (isLocalPlayer && player && player.cameraRoot) player.cameraRoot.localPosition = camRest - Vector3.up * sitDrop * k;
            var ui = Vineyard.UI.GameUI.Instance;
            if (isLocalPlayer && ui != null && ui.seatHint) Vineyard.UI.GameUI.Show(ui.seatHint.gameObject, IsSeated && !Vineyard.UI.UiFocus.Modal);
            for (int i = 0; i < body.Length; i++)
                if (body[i]) body[i].localPosition = bodyRest[i] - Vector3.up * sitDrop * k;
        }

        void OnGUI()
        {
            if (!isLocalPlayer || !IsSeated || Vineyard.UI.UiFocus.Modal || Vineyard.UI.GameUI.Instance != null) return;
            hintStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter, richText = true };
            var r = new Rect(0, Mathf.Round(Screen.height * 0.5f + 150f), Screen.width, 22);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), "[Space] Stand up", hintStyle);
            GUI.color = Vineyard.UI.GuiGamma.C(new Color(0.85f, 0.82f, 0.75f));
            GUI.Label(r, Vineyard.UI.GuiGamma.Rich("<color=#FFD98A>[Space]</color> Stand up"), hintStyle);
            GUI.color = old;
        }
    }
}
