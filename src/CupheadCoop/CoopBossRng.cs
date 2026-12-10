using System;
using UnityEngine;

namespace CupheadCoop
{
    /// <summary>
    /// Isolated, zero-allocation deterministic PRNG (xorshift32) used by CupheadCoop v2.0.0
    /// Harmony hooks and per-boss transpilers. Because cosmetic SFX, VFX, particles, and player
    /// shots continue calling UnityEngine.Random directly, they never drift this boss RNG stream.
    /// When IsActive is false (solo play or outside a connected co-op level), every helper
    /// transparently delegates to UnityEngine.Random.
    /// </summary>
    public static class CoopBossRng
    {
        private const uint FallbackNonZeroSeed = 0x6D2B79F5u;

        private static uint _state = FallbackNonZeroSeed;
        private static int _currentSeed;
        private static bool _isActive;
        private static long _drawCount;
        private static bool _nextPlayerToggle;

        public static bool IsActive { get { return _isActive; } }
        public static int CurrentSeed { get { return _currentSeed; } }
        public static long CurrentDrawCount { get { return _drawCount; } }

        public static void Seed(int seed)
        {
            _currentSeed = seed;
            uint s = unchecked((uint)seed);
            // Mix bits with SplitMix-style avalanche so small sequential seeds diverge cleanly
            s ^= s >> 16;
            s *= 0x85EBCA6Bu;
            s ^= s >> 13;
            s *= 0xC2B2AE35u;
            s ^= s >> 16;
            _state = (s == 0u) ? FallbackNonZeroSeed : s;
            _drawCount = 0L;
            _nextPlayerToggle = false;
        }

        public static void SetActive(bool active)
        {
            _isActive = active;
        }

        public static uint NextUInt()
        {
            uint x = _state;
            if (x == 0u) x = FallbackNonZeroSeed;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _state = x;
            _drawCount++;
            return x;
        }

        public static float Value()
        {
            if (!_isActive)
                return UnityEngine.Random.value;

            // 24-bit mantissa precision in [0.0f, 1.0f)
            return (NextUInt() & 0x00FFFFFFu) / 16777216.0f;
        }

        public static float RangeFloat(float min, float max)
        {
            if (!_isActive)
                return UnityEngine.Random.Range(min, max);

            if (min == max)
                return min;
            if (min > max)
            {
                float tmp = min;
                min = max;
                max = tmp;
            }
            return min + Value() * (max - min);
        }

        public static int RangeInt(int min, int max)
        {
            if (!_isActive)
                return UnityEngine.Random.Range(min, max);

            if (min == max)
                return min;
            if (min > max)
            {
                int tmp = min;
                min = max;
                max = tmp;
            }
            uint span = unchecked((uint)(max - min));
            if (span == 0u)
                return min;
            return min + (int)(NextUInt() % span);
        }

        public static bool NextBool()
        {
            if (!_isActive)
                return UnityEngine.Random.Range(0, 2) == 0;

            return (NextUInt() & 1u) == 0u;
        }

        public static int NextPosOrNeg()
        {
            if (!_isActive)
                return UnityEngine.Random.Range(0, 2) == 0 ? 1 : -1;

            return ((NextUInt() & 1u) == 0u) ? 1 : -1;
        }

        public static AbstractPlayerController PickDeterministicPlayer(bool randomChoice)
        {
            AbstractPlayerController p1 = PlayerManager.GetPlayer(PlayerId.PlayerOne);
            AbstractPlayerController p2 = PlayerManager.GetPlayer(PlayerId.PlayerTwo);

            bool p1Alive = (p1 != null && !p1.IsDead);
            bool p2Alive = (p2 != null && !p2.IsDead);

            if (p1Alive && p2Alive)
            {
                bool pickP1;
                if (randomChoice)
                {
                    pickP1 = NextBool();
                }
                else
                {
                    pickP1 = !_nextPlayerToggle;
                    _nextPlayerToggle = !_nextPlayerToggle;
                }
                return pickP1 ? p1 : p2;
            }
            if (p1Alive)
                return p1;
            if (p2Alive)
                return p2;
            return p1 != null ? p1 : p2;
        }
    }
}
