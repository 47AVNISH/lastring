using System;

namespace LastRing.Core
{
    /// <summary>Battle-royale zone state machine. Pure logic: the host advances
    /// it, clients receive snapshots and render it. The circle shrinks in
    /// phases — hold, shrink, hold, shrink — and anyone outside takes damage.</summary>
    public sealed class ZoneSim
    {
        public float CenterX, CenterZ;      // current circle centre
        public float Radius;                // current circle radius
        public int Phase;                   // completed shrink cycles
        public float Timer;                 // seconds left in current state
        public bool Shrinking;              // true while animating to TargetRadius
        public bool Done;                   // reached minimum radius

        // Target of the in-flight shrink.
        public float TargetRadius;
        public float TargetCenterX, TargetCenterZ;

        // Snapshot of where the in-flight shrink started (for interpolation).
        private float _fromRadius;
        private float _fromCenterX, _fromCenterZ;
        private float _shrinkDuration;

        private readonly Prng _rng;

        public ZoneSim(uint seed)
        {
            _rng = new Prng(seed ^ 0x5A1E317u);
            CenterX = 0f;
            CenterZ = 0f;
            Radius = Rules.ZoneStartRadius;
            Phase = 0;
            Shrinking = false;
            Done = false;
            Timer = Rules.ZonePhaseWait;
            ScheduleNext();
        }

        /// <summary>Pick the next (smaller) circle: radius shrinks geometrically
        /// and the centre moves so the new circle lies inside the current one.</summary>
        private void ScheduleNext()
        {
            _fromRadius = Radius;
            _fromCenterX = CenterX;
            _fromCenterZ = CenterZ;
            TargetRadius = Math.Max(Rules.ZoneEndRadius, Radius * ShrinkFactor);
            float maxShift = (Radius - TargetRadius) * 0.55f;
            float dx = 0f, dz = 0f;
            if (maxShift > 0.5f) _rng.InsideCircle(maxShift, out dx, out dz);
            TargetCenterX = CenterX + dx;
            TargetCenterZ = CenterZ + dz;
        }

        /// <summary>Advance the simulation by dt seconds. Damage is applied by
        /// the host separately via <see cref="NeedsDamage"/>.</summary>
        public void Tick(float dt)
        {
            if (Done || dt <= 0f) return;

            Timer -= dt;
            if (Timer > 0f)
            {
                if (Shrinking) Interpolate();
                return;
            }

            if (Shrinking)
            {
                // Shrink finished — snap to target, schedule next hold.
                Radius = TargetRadius;
                CenterX = TargetCenterX;
                CenterZ = TargetCenterZ;
                Shrinking = false;
                Phase++;

                if (Radius <= Rules.ZoneEndRadius + 0.01f)
                {
                    Done = true;
                    Timer = 0f;
                    return;
                }

                ScheduleNext();
                Timer = Rules.ZonePhaseWait;
            }
            else
            {
                // Hold finished — begin shrinking (target already scheduled).
                Shrinking = true;
                _shrinkDuration = Math.Max(0.1f, Rules.ZoneShrinkTime);
                Timer = _shrinkDuration;
                Interpolate();
            }
        }

        private const float ShrinkFactor = 0.72f;

        private void Interpolate()
        {
            float t = 1f - Timer / _shrinkDuration;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            Radius = _fromRadius + (TargetRadius - _fromRadius) * t;
            CenterX = _fromCenterX + (TargetCenterX - _fromCenterX) * t;
            CenterZ = _fromCenterZ + (TargetCenterZ - _fromCenterZ) * t;
        }

        /// <summary>True when a world point is inside the current circle.</summary>
        public bool Contains(float x, float z, float margin = 0f)
        {
            float r = Radius + margin;
            float dx = x - CenterX, dz = z - CenterZ;
            return dx * dx + dz * dz <= r * r;
        }

        /// <summary>True when a point is outside → takes zone damage.</summary>
        public bool NeedsDamage(float x, float z) => !Contains(x, z);

        /// <summary>Seconds until the zone state changes (hold → shrink).</summary>
        public float TimeUntilChange => Math.Max(0f, Timer);
    }
}
