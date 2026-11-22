using UnityEngine;

namespace HuntingGame.Senses
{
    [CreateAssetMenu(fileName = "AnimalSenseSettings", menuName = "Hunting Game/Animal Sense Settings")]
    public class AnimalSenseSettings : ScriptableObject
    {
        public float sightRange = 70f;
        public float sightDegrees = 80f;
        public float sprintHearRange = 26.4f;
        public float walkHearRange = 12f;
        public float crouchHearRange = 4.375f;
        public float smellRange = 41.6f;
        public float smellDegrees = 70f;
        public float tickInterval = 0.3f;
        public float reducedRangeScale = 1f;
    }
}
