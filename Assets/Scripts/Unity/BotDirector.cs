using System;
using System.Collections.Generic;
using LastRing.Core;

namespace LastRing.Unity
{
    /// <summary>Solo-practice bot roster. Lives only on the host; each brain
    /// drives one <see cref="PlayerState"/> inside the authoritative sim. The
    /// director's only job beyond stepping the brains is handing fired shots
    /// to the host so tracers, gunshots and the wire event match a real
    /// client's.</summary>
    public sealed class BotDirector
    {
        private readonly List<BotBrain> _brains = new List<BotBrain>();

        /// <summary>Raised after a bot shot has already been applied to the
        /// sim. The host broadcasts <c>EvFired</c> and plays the local FX.</summary>
        public Action<PlayerState, BotBrain.Shot> OnShot;

        public int Count => _brains.Count;

        /// <summary>Diagnostics for the host overlay: total shots requested
        /// by bots and how many are holding a visible enemy.</summary>
        public int Shots { get; private set; }
        public int WithTarget { get; private set; }

        public void Add(MatchSim sim, PlayerState p, uint seed, float skill)
        {
            _brains.Add(new BotBrain(sim, p, seed, skill));
        }

        public void Tick(float dt)
        {
            WithTarget = 0;
            for (int i = 0; i < _brains.Count; i++)
            {
                var b = _brains[i];
                if (b == null || b.P == null || !b.P.Connected) continue;
                if (b.HasTarget) WithTarget++;
                if (b.Tick(dt, out var shot))
                {
                    Shots++;
                    OnShot?.Invoke(b.P, shot);
                }
            }
        }

        public void Clear() => _brains.Clear();
    }
}
