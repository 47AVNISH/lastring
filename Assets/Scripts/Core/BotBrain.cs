using System;

namespace LastRing.Core
{
    /// <summary>A solo-practice opponent. One brain drives one
    /// <see cref="PlayerState"/> on the host: it picks a target, moves with
    /// wall sliding, and resolves its own hitscan hits through the same
    /// <see cref="MatchSim"/> APIs a client uses. The sim stays authoritative;
    /// a brain is only a stand-in client.
    ///
    /// Deliberately simple: advance, strafe, burst-fire. No looting, no
    /// vehicles, no revives. Everything is deterministic per seed so bot
    /// behaviour can be unit-tested.</summary>
    public sealed class BotBrain
    {
        public readonly PlayerState P;

        private readonly MatchSim _sim;
        private readonly Prng _rng;
        private readonly float _skill;      // 0..1, accuracy/reaction scaler

        private PlayerState _target;        // enemy currently engaged
        private PlayerState _advance;       // nearest enemy even without LOS
        private float _senseTimer;
        private float _reactTimer;          // delay between seeing and shooting
        private float _strafeTimer;
        private int _strafeSign = 1;
        private float _burstLeft;
        private float _burstPause;
        private float _detourTimer;
        private float _detourYaw;
        private float _stuckTimer;
        private float _lastX, _lastZ;
        private float _moveX, _moveZ;      // last walked direction (for facing)

        /// <summary>Diagnostics: is this brain currently holding a visible
        /// enemy? The host shows the totals in its diag line.</summary>
        public bool HasTarget => _target != null;
        public int TargetId => _target != null ? _target.Id : -1;

        public BotBrain(MatchSim sim, PlayerState p, uint seed, float skill = 0.5f)
        {
            _sim = sim;
            P = p;
            _rng = new Prng(seed);
            _skill = Clamp01(skill);
            _strafeSign = _rng.NextDouble() < 0.5 ? -1 : 1;
            _lastX = p.X;
            _lastZ = p.Z;
        }

        /// <summary>Data for the host's tracer/sound. The hit itself has
        /// already been applied to the sim when this is returned.</summary>
        public struct Shot
        {
            public float Ox, Oy, Oz;        // muzzle
            public float Dx, Dy, Dz;        // direction
            public int HitId;               // -1 = miss
            public float Distance;
        }

        /// <summary>One fixed simulation step. Returns true when the bot fired
        /// this tick; the caller only has to broadcast the tracer.</summary>
        public bool Tick(float dt, out Shot shot)
        {
            shot = default;
            if (_sim == null || P == null) return false;
            if (_sim.State != GameState.Playing) return false;
            if (!P.Alive || P.Downed || P.InVehicle) return false;

            Sense(dt);
            Move(dt);
            Aim(dt);
            return TryFire(dt, out shot);
        }

        /* ---------------- perception ---------------- */

        private void Sense(float dt)
        {
            _senseTimer -= dt;
            if (_senseTimer > 0f) return;
            _senseTimer = 0.20f;

            var previous = _target;
            _target = null;
            _advance = null;
            float best = float.MaxValue, bestAdvance = float.MaxValue;

            foreach (var e in _sim.Players)
            {
                if (e == P || !e.Alive || e.Team == P.Team) continue;
                float dx = e.X - P.X, dz = e.Z - P.Z;
                float d = dx * dx + dz * dz;
                if (d < bestAdvance) { bestAdvance = d; _advance = e; }
                if (d > 45f * 45f) continue;
                // Downed enemies are executable but not worth prioritising
                // over a standing threat.
                float weight = e.Downed ? d * 2.5f : d;
                if (weight >= best) continue;
                if (!HasLineOfSight(P, e)) continue;
                best = weight;
                _target = e;
            }

            // Reaction delay only when a NEW enemy is picked up. Re-arming it
            // on every sense cycle would mean a bot that keeps its target
            // never actually pulls the trigger.
            if (_target != null && _target != previous)
                _reactTimer = Math.Max(_reactTimer, 0.32f - _skill * 0.20f);
        }

        private bool HasLineOfSight(PlayerState a, PlayerState b)
        {
            float ax = a.X, ay = a.Y + 1.45f, az = a.Z;
            float bx = b.X, by = b.Y + 1.35f, bz = b.Z;
            // Walk the segment; a solid only blocks if its top is above the
            // ray at that point (low cover can be shot over).
            for (float t = 0.10f; t < 0.95f; t += 0.055f)
            {
                float x = ax + (bx - ax) * t;
                float y = ay + (by - ay) * t;
                float z = az + (bz - az) * t;
                if (InsideSolid(x, z, y)) return false;
            }
            return true;
        }

        private bool InsideSolid(float x, float z, float y)
        {
            var solids = _sim.Solids;
            for (int i = 0; i < solids.Count; i++)
            {
                var s = solids[i];
                if (y <= s.Top
                    && x >= s.MinX && x <= s.MaxX
                    && z >= s.MinZ && z <= s.MaxZ)
                    return true;
            }
            return false;
        }

        /* ---------------- movement ---------------- */

        private void Move(float dt)
        {
            if (P.ReloadTimer > 0f)
            {
                // Reloading bots hold still behind cover rather than strafing
                // into a wall; it also reads as a deliberate action.
                P.Moving = false;
                return;
            }

            float dirX, dirZ;
            if (_target != null)
            {
                float dx = _target.X - P.X, dz = _target.Z - P.Z;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                if (d > 1e-3f) { dx /= d; dz /= d; }
                _strafeTimer -= dt;
                if (_strafeTimer <= 0f)
                {
                    _strafeTimer = _rng.Range(0.7f, 1.5f);
                    if (_rng.NextDouble() < 0.45) _strafeSign = -_strafeSign;
                }
                if (d > 17f) { dirX = dx; dirZ = dz; }               // close in
                else if (d < 6.5f) { dirX = -dx + -dz * _strafeSign * 0.7f;
                                     dirZ = -dz + dx * _strafeSign * 0.7f; }
                else { dirX = -dz * _strafeSign; dirZ = dx * _strafeSign; }
            }
            else
            {
                GetObjective(out float ox, out float oz);
                float dx = ox - P.X, dz = oz - P.Z;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                if (d > 1.5f) { dirX = dx / d; dirZ = dz / d; }
                else { dirX = 0f; dirZ = 0f; }
            }

            float len = MathF.Sqrt(dirX * dirX + dirZ * dirZ);
            if (len < 1e-3f) { dirX = 0f; dirZ = 0f; }
            else { dirX /= len; dirZ /= len; }

            // Personal space. Bots have no physics body, so without a nudge
            // they stack into one point and point-blank shots lose their
            // direction. Push away from every nearby body, friend or foe.
            float sepX = 0f, sepZ = 0f;
            foreach (var o in _sim.Players)
            {
                if (o == P || !o.Alive || o.InVehicle) continue;
                float ox = P.X - o.X, oz = P.Z - o.Z;
                float od2 = ox * ox + oz * oz;
                if (od2 > 2.56f || od2 < 1e-4f) continue;
                float od = MathF.Sqrt(od2);
                float push = (1.6f - od) / 1.6f;
                sepX += ox / od * push;
                sepZ += oz / od * push;
            }
            dirX += sepX * 1.15f;
            dirZ += sepZ * 1.15f;

            len = MathF.Sqrt(dirX * dirX + dirZ * dirZ);
            if (len < 1e-3f) { P.Moving = false; return; }
            dirX /= len; dirZ /= len;
            _moveX = dirX;
            _moveZ = dirZ;

            if (_detourTimer > 0f)
            {
                _detourTimer -= dt;
                float a = _detourYaw * (MathF.PI / 180f);
                float ca = MathF.Cos(a), sa = MathF.Sin(a);
                float tx = dirX * ca - dirZ * sa;
                float tz = dirX * sa + dirZ * ca;
                dirX = tx; dirZ = tz;
            }

            float speed = Rules.PlayerSpeed * (0.82f + _skill * 0.18f);
            float step = speed * dt;
            bool moved = Step(ref P.X, ref P.Z, dirX, dirZ, step);

            // Stuck watchdog: no real progress for 1.2 s means a corner or a
            // dead-end; pick a random heading for a moment.
            float progress = Dist(P.X, P.Z, _lastX, _lastZ);
            _lastX = P.X; _lastZ = P.Z;
            if (progress < step * 0.25f)
            {
                _stuckTimer += dt;
                if (_stuckTimer > 1.2f && _detourTimer <= 0f)
                {
                    _stuckTimer = 0f;
                    _detourTimer = _rng.Range(0.6f, 1.2f);
                    _detourYaw = _rng.Range(-140f, 140f);
                    _strafeSign = -_strafeSign;
                }
            }
            else _stuckTimer = 0f;

            P.Moving = moved;
        }

        private bool Step(ref float x, ref float z, float dx, float dz, float step)
        {
            if (TryStep(x, z, dx, dz, step, out float nx, out float nz))
            { x = nx; z = nz; return true; }

            // Whisker fan: rotate away from the wall in increasing angles and
            // take the first clear heading. Without this a bot walking into a
            // long wall (a building, the Ridge outcrop) would only ever slide
            // and could circle it forever.
            for (int i = 0; i < 8; i++)
            {
                float deg = (i % 2 == 0 ? 1f : -1f) * (35f + (i / 2) * 35f);
                float a = deg * (MathF.PI / 180f);
                float ca = MathF.Cos(a), sa = MathF.Sin(a);
                float tx = dx * ca - dz * sa;
                float tz = dx * sa + dz * ca;
                if (TryStep(x, z, tx, tz, step, out nx, out nz))
                { x = nx; z = nz; _moveX = tx; _moveZ = tz; return true; }
            }
            return false;
        }

        private bool TryStep(float x, float z, float dx, float dz, float step,
            out float nx, out float nz)
        {
            float half = Rules.MapHalfSize - 1.5f;
            nx = Clamp(x + dx * step, -half, half);
            nz = Clamp(z + dz * step, -half, half);

            bool bx = Blocked(nx, z);
            bool bz = Blocked(x, nz);
            if (!bx && !bz) return true;
            if (!bx) { nz = z; return true; }      // slide along a wall
            if (!bz) { nx = x; return true; }
            return false;
        }

        private bool Blocked(float x, float z)
        {
            const float r = 0.45f;
            var solids = _sim.Solids;
            for (int i = 0; i < solids.Count; i++)
            {
                var s = solids[i];
                if (s.Top < 0.45f) continue;       // paint, not an obstacle
                if (x > s.MinX - r && x < s.MaxX + r &&
                    z > s.MinZ - r && z < s.MaxZ + r)
                    return true;
            }
            return false;
        }

        private void GetObjective(out float x, out float z)
        {
            if (_sim.Mode == MatchMode.Domination)
            {
                // Take the nearest flag that is not ours; otherwise hold the
                // closest friendly flag.
                byte mine = P.Team == Team.Alpha ? (byte)0 : (byte)1;
                MatchSim.CapturePoint best = default;
                float bestD = float.MaxValue;
                MatchSim.CapturePoint hold = default;
                float holdD = float.MaxValue;
                for (int i = 0; i < _sim.Points.Length; i++)
                {
                    var pt = _sim.Points[i];
                    float d = Dist2(P.X, P.Z, pt.X, pt.Z);
                    if (pt.Owner != mine && d < bestD) { bestD = d; best = pt; }
                    if (pt.Owner == mine && d < holdD) { holdD = d; hold = pt; }
                }
                if (bestD < float.MaxValue) { x = best.X; z = best.Z; return; }
                if (holdD < float.MaxValue) { x = hold.X; z = hold.Z; return; }
            }

            if (_sim.Mode == MatchMode.Royale && _sim.Zone != null)
            {
                x = _sim.Zone.CenterX;
                z = _sim.Zone.CenterZ;
                return;
            }

            if (_advance != null) { x = _advance.X; z = _advance.Z; return; }
            x = 0f; z = 0f;
        }

        /* ---------------- aim + fire ---------------- */

        private void Aim(float dt)
        {
            float want;
            if (_target != null)
                want = AngleTo(_target.X - P.X, _target.Z - P.Z);
            else if (P.Moving)
                want = AngleTo(_moveX, _moveZ);
            else
                want = P.Yaw;

            // Smooth turn (bots should not snap-aim like a turret).
            float diff = DeltaAngle(P.Yaw, want);
            float turn = 260f * dt;
            P.Yaw = Normalize(P.Yaw + Clamp(diff, -turn, turn));

            // Weapon pose for other players: raise the gun while a target is
            // in sight and tilt it at them. Purely visual — the shot gate in
            // TryFire is untouched — but it makes a bot read as aiming at
            // you instead of staring level with the gun flat.
            P.Aiming = _target != null;
            float wantPitch = 0f;
            if (_target != null)
            {
                float dx = _target.X - P.X, dz = _target.Z - P.Z;
                float dy = (_target.Y + 1.35f) - (P.Y + 1.45f);
                float len = MathF.Sqrt(dx * dx + dz * dz);
                if (len > 0.5f)
                    wantPitch = Clamp(-MathF.Atan2(dy, len) * (180f / MathF.PI),
                        -70f, 55f);
            }
            float pDiff = Clamp(wantPitch - P.Pitch, -300f * dt, 300f * dt);
            P.Pitch += pDiff;
        }

        private bool TryFire(float dt, out Shot shot)
        {
            shot = default;
            if (_reactTimer > 0f) _reactTimer -= dt;
            if (_burstPause > 0f) _burstPause -= dt;
            if (_target == null) { _burstLeft = 0f; return false; }
            if (!_sim.CanFire(P)) return false;
            if (_reactTimer > 0f || _burstPause > 0f) return false;

            var def = Weapons.Get(P.CurGun.Base);
            float dist = Dist(P.X, P.Z, _target.X, _target.Z);
            if (dist > def.Range * 0.95f) return false;

            // Aim cone: a bot facing away still needs a moment to turn. At
            // knife range the cone is dropped — two bodies that drifted into
            // each other should still trade shots instead of circling.
            float yawTo = AngleTo(_target.X - P.X, _target.Z - P.Z);
            float gate = dist < 3f ? 110f : 32f;
            if (MathF.Abs(DeltaAngle(P.Yaw, yawTo)) > gate) return false;

            // Hit chance falls with range and rises with skill; a strafing
            // target is a little harder to track.
            float acc = _skill * (1.05f - dist * 0.021f);
            if (_target.Moving) acc *= 0.85f;
            acc = Clamp(acc, 0.08f, 0.72f);
            bool hit = _rng.NextDouble() < acc;

            bool head = hit && _rng.NextDouble() < 0.06 + _skill * 0.10;

            // Direction with a small random cone so misses visibly miss.
            float ang = (float)((_rng.NextDouble() * 2.0 - 1.0) * (1.2f + (1f - _skill) * 2.5f));
            float rad = ang * (MathF.PI / 180f);
            float dx0 = _target.X - P.X, dz0 = _target.Z - P.Z;
            float len = MathF.Sqrt(dx0 * dx0 + dz0 * dz0);
            if (len < 0.35f)
            {
                // Overlapping bodies: aim where the bot is looking.
                float yr = P.Yaw * (MathF.PI / 180f);
                dx0 = MathF.Sin(yr); dz0 = MathF.Cos(yr);
            }
            else { dx0 /= len; dz0 /= len; }
            float ca = MathF.Cos(rad), sa = MathF.Sin(rad);
            float dx = dx0 * ca - dz0 * sa;
            float dz = dx0 * sa + dz0 * ca;
            float dy = ((_target.Y + 1.15f) - (P.Y + 1.45f)) / MathF.Max(1f, len);

            float ox = P.X + dx * 0.55f;
            float oy = P.Y + 1.45f;
            float oz = P.Z + dz * 0.55f;

            int pellets = hit ? Math.Max(1, def.Pellets) : 0;
            if (!_sim.ConsumeShot(P)) return false;
            if (hit)
                _sim.ApplyHit(P, _target.Id, dist, head, pellets);

            shot = new Shot
            {
                Ox = ox, Oy = oy, Oz = oz,
                Dx = dx, Dy = dy, Dz = dz,
                HitId = hit ? _target.Id : -1,
                Distance = dist,
            };

            // Burst rhythm: 4-8 rounds, then a short breathing gap. Keeps
            // bots from lasering a target at a fixed rate forever.
            _burstLeft -= 1;
            if (_burstLeft <= 0f)
            {
                _burstLeft = _rng.Range(4f, 9f);
                _burstPause = _rng.Range(0.35f, 1.05f) * (1.35f - _skill * 0.5f);
            }
            return true;
        }

        /* ---------------- math helpers ---------------- */

        private static float AngleTo(float dx, float dz)
            => Normalize((float)(Math.Atan2(dx, dz) * 180.0 / Math.PI));

        private static float DeltaAngle(float from, float to)
            => Normalize(to - from + 180f) - 180f;

        private static float Normalize(float deg)
        {
            deg %= 360f;
            if (deg < 0f) deg += 360f;
            return deg;
        }

        private static float Dist(float ax, float az, float bx, float bz)
        {
            float dx = bx - ax, dz = bz - az;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private static float Dist2(float ax, float az, float bx, float bz)
        {
            float dx = bx - ax, dz = bz - az;
            return dx * dx + dz * dz;
        }

        private static float Clamp(float v, float lo, float hi)
            => v < lo ? lo : v > hi ? hi : v;

        private static float Clamp01(float v) => Clamp(v, 0f, 1f);
    }
}
