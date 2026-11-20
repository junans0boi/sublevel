using System;

namespace Game.Core
{
    // The bolt cycle of a bolt action (ADR-488) as pure functions of t = 0..1 through WeaponDef.BoltCycleSeconds after
    // a shot: the handle comes up and back (OpenAt: the click, the spent case flies out), then forward and down
    // (CloseAt: the clack), and the weapon settles back into the hold. Sounds, the case, the handle and the pose read it.
    public static class BoltMotion
    {
        public const float OpenAt = 0.4f, CloseAt = 0.7f;

        static float Ramp(float t, float a, float b) => t <= a ? 0f : t >= b ? 1f : (t - a) / (b - a);
        static float Ease(float x) => x * x * (3f - 2f * x);

        public static float OpenSeconds(WeaponDef w) => w != null ? w.BoltCycleSeconds * OpenAt : 0f;
        public static float CloseSeconds(WeaponDef w) => w != null ? w.BoltCycleSeconds * CloseAt : 0f;

        // Handle turned up off its lug, 0 (down, locked) .. 1 (up).
        public static float Lift(float t) => Ease(Ramp(t, 0.2f, 0.3f)) * (1f - Ease(Ramp(t, 0.62f, CloseAt)));
        // Bolt drawn back, 0 (shut) .. 1 (fully back); fully back exactly at OpenAt.
        public static float Travel(float t) => Ease(Ramp(t, 0.3f, OpenAt)) * (1f - Ease(Ramp(t, 0.48f, 0.6f)));

        // The weapon cants its right side up toward the eye and dips a little while the right hand works the bolt.
        public static ActionPose Pose(float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            float inOut = Ease(Ramp(t, 0.08f, 0.22f)) * (1f - Ease(Ramp(t, 0.75f, 1f)));
            return new ActionPose { Down = 0.03f * inOut, PitchDeg = 5f * inOut, RollDeg = -14f * inOut, RightBlend = Ease(Ramp(t, 0.1f, 0.2f)) * (1f - Ease(Ramp(t, 0.72f, 0.85f))) };
        }
    }
}
