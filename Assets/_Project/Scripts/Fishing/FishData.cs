using UnityEngine;

namespace Vineyard.Fishing
{
    /// <summary>
    /// One kind of fish. Create more with Assets > Create > Vineyard > Fish and add them to the
    /// <see cref="FishTable"/> (Resources/Fishing/FishTable): that is all a new fish needs.
    /// </summary>
    [CreateAssetMenu(menuName = "Vineyard/Fish", fileName = "Fish")]
    public class FishData : ScriptableObject
    {
        public string displayName = "Fish";
        [Tooltip("Relative chance of catching this fish. Chances are weight / sum of all weights, " +
                 "so 60 / 35 / 5 means 60 %, 35 % and 5 %.")]
        [Min(0f)] public float weight = 1f;
        [Tooltip("Money the fisherman pays for one.")]
        [Min(0)] public int sellPrice = 1;
        [Tooltip("Model shown in front of the camera when it is caught.")]
        public GameObject model;
    }
}
