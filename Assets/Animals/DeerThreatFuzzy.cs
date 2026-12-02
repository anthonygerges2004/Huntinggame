using UnityEngine;

namespace HuntingGame.Senses
{
    /// <summary>
    /// Fuzzy score for how threatening the hunter is to a deer.
    /// Each sense (smell, hearing, sight) is a zero-order Sugeno rule base: triangular
    /// close/medium/far distance sets that sum to one, with constant consequents blended by
    /// weighted average (hearing also crosses distance with quiet/walk/sprint noise sets).
    /// The three senses are then combined with a bounded corroboration sum:
    /// strongest + 0.18 × (the other two) × (1 − strongest). It stays within 0–1 and never
    /// decreases when any sense rises, so extra senses add alarm without overshooting.
    /// Deer notice a scent or a still shape and stare. They sprint when the hunter
    /// is very close, moves in view, or makes a sudden noise.
    /// </summary>
    public static class DeerThreatFuzzy
    {
        /// <summary>
        /// What the deer can sense this moment: distance, its sense ranges, wind direction, line of sight,
        /// the hunter's noise and the time of day.
        /// </summary>
        public struct Sample
        {
            public float distance;
            public float smellRange;
            public float hearRange;
            public float sightRange;
            /// <summary>1 = scent blowing toward the deer, -1 = scent blowing away.</summary>
            public float windAlignment;
            /// <summary>1 = looking straight at the hunter. Ignored when the view is blocked.</summary>
            public float viewDot;
            public float viewEdgeDot;
            public bool viewBlocked;
            /// <summary>0–1 of the hunter's body with a clear line. 0 keeps a full look, for older samples.</summary>
            public float viewClear;
            /// <summary>0 = still or crouched, 0.5 = walking, 1 = sprinting. Hear range must be &gt; 0.</summary>
            public float noise;
            /// <summary>0–1 day cycle. Negative means daytime, so tests are not tied to the clock.</summary>
            public float timeOfDay;
        }

        /// <summary>How threatening the hunter is to the deer, from 0 (unaware) to 1 (bolt now).</summary>
        public static float Evaluate(Sample sample)
        {
            float smell = SmellScore(sample);
            float hear = HearScore(sample);
            float sight = SightScore(sample, BandAt(sample.timeOfDay));

            float strongest = Mathf.Max(smell, Mathf.Max(hear, sight));
            float corroboration = smell + hear + sight - strongest;
            return Mathf.Clamp01(strongest + 0.18f * corroboration * (1f - strongest));
        }

        // Linear close/medium/far memberships sum to one. Their weighted consequents
        // blend continuously, including a fade to zero at the actual detection limit.
        static float DistanceRules(float distance, float range, float close, float medium, float far)
        {
            if (range <= 0f || distance >= range) return 0f;
            float ratio = Mathf.Clamp01(distance / range);
            float nearby = Mathf.Lerp(close, medium, Mathf.InverseLerp(0.12f, 0.52f, ratio));
            float score = Mathf.Lerp(nearby, far, Mathf.InverseLerp(0.52f, 0.84f, ratio));
            return score * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.84f, 1f, ratio)));
        }

        static float SmellScore(Sample sample)
        {
            float plume = Mathf.InverseLerp(-0.25f, 0.85f, sample.windAlignment);
            return plume * DistanceRules(sample.distance, sample.smellRange, 0.78f, 0.44f, 0.34f);
        }

        static float HearScore(Sample sample)
        {
            float walk = Mathf.InverseLerp(0.15f, 0.50f, sample.noise);
            float sprint = Mathf.InverseLerp(0.50f, 1f, sample.noise);
            float close = Mathf.Lerp(Mathf.Lerp(0.32f, 0.78f, walk), 0.97f, sprint);
            float medium = Mathf.Lerp(Mathf.Lerp(0.19f, 0.66f, walk), 0.88f, sprint);
            float far = Mathf.Lerp(Mathf.Lerp(0.10f, 0.35f, walk), 0.66f, sprint);
            return DistanceRules(sample.distance, sample.hearRange, close, medium, far)
                * Mathf.Clamp01(sample.noise / 0.15f);
        }

        static float SightScore(Sample sample, Daylight light)
        {
            if (sample.viewBlocked || sample.viewDot <= sample.viewEdgeDot || sample.sightRange <= 0f || sample.distance >= sample.sightRange) return 0f;
            float facing = Mathf.InverseLerp(sample.viewEdgeDot, 1f, sample.viewDot);
            float angular = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(facing * 4f))
                * Mathf.Lerp(0.72f, 1f, facing);
            float moving = Mathf.InverseLerp(0f, 0.5f, sample.noise);
            float close = Mathf.Lerp(0.50f, 0.86f, moving);
            close = Mathf.Lerp(0.9f, close, Mathf.InverseLerp(2f, 7f, sample.distance));
            // Keep a weak, clear sighting actionable at the outer edge of the view.
            float score = DistanceRules(sample.distance, sample.sightRange / 0.84f, close,
                Mathf.Lerp(0.44f, 0.74f, moving), Mathf.Lerp(0.32f, 0.55f, moving));
            // Fade out over the last 12% of the view instead of dropping to zero at the limit,
            // so a hunter standing right at the edge doesn't flicker in and out of sight.
            score *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.88f * sample.sightRange, sample.sightRange, sample.distance));
            float clear = sample.viewClear > 0f ? Mathf.Clamp01(sample.viewClear) : 1f;
            return Mathf.Clamp01(score * angular * clear * (1f + 0.15f * light.dusk - 0.28f * light.night));
        }

        struct Daylight
        {
            public float dusk;
            public float night;
        }

        static Daylight BandAt(float time)
        {
            if (time < 0f)
                return new Daylight { dusk = 0f, night = 0f };

            time = Mathf.Repeat(time, 1f);
            return new Daylight
            {
                // The world clock puts sunset at 0.5 and sunrise at 0.7.
                dusk = Mathf.Max(Trap(time, 0.68f, 0.70f, 0.74f, 0.84f), Trap(time, 0.34f, 0.46f, 0.52f, 0.62f)),
                night = Trap(time, 0.5f, 0.58f, 0.68f, 0.78f)
            };
        }

        static float Trap(float x, float a, float b, float c, float d)
        {
            if (x <= a || x >= d)
                return 0f;
            if (x >= b && x <= c)
                return 1f;
            if (x < b)
                return (x - a) / Mathf.Max(0.0001f, b - a);
            return (d - x) / Mathf.Max(0.0001f, d - c);
        }

    }
}
