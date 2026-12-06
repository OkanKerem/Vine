namespace Vineyard.UI
{
    /// <summary>
    /// Set while a modal gameplay panel (e.g. the upgrade panel) is open: the cursor stays free for clicking,
    /// and the player's look / movement / click-to-lock handling stands down until the panel closes.
    /// </summary>
    public static class UiFocus
    {
        public static bool Modal;

        /// <summary>
        /// Set while a minigame (fishing) runs: the cursor stays locked and the keys go to the minigame, but the player
        /// can't walk, look around or use other interactions.
        /// </summary>
        public static bool Frozen;
    }
}
