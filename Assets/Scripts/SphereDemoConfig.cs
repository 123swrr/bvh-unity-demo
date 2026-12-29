using UnityEngine;

namespace BvhDemo
{
    public struct SphereInitialState
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Radius;
        public float Mass;
    }

    /// <summary>
    /// 确定性场景生成器：
    /// 保证 Unity PhysX 与后续自研 C++ 物理引擎使用完全一致的初始球体状态，方便公平对比。
    /// </summary>
    public static class SphereDemoConfig
    {
        public const int DefaultSeed = 20261228;
        public static readonly Vector3 BoxHalfExtents = new Vector3(12f, 10f, 12f);
        public static readonly Vector3 DefaultGravity = new Vector3(0f, -9.8f, 0f);
        public const float FixedStepDt = 1f / 60f;

        public static SphereInitialState[] GenerateInitialSpheres(int count, int seed = DefaultSeed)
        {
            var rng = new System.Random(seed);
            var states = new SphereInitialState[count];

            float minX = -BoxHalfExtents.x + 1.5f;
            float maxX = BoxHalfExtents.x - 1.5f;
            float minY = -BoxHalfExtents.y + 1.5f;
            float maxY = BoxHalfExtents.y - 1.5f;
            float minZ = -BoxHalfExtents.z + 1.5f;
            float maxZ = BoxHalfExtents.z - 1.5f;

            for (int i = 0; i < count; i++)
            {
                float r = Lerp(0.38f, 0.72f, (float)rng.NextDouble());
                float mass = r * r * r * 4.0f; // 质量近似与体积成正比

                float px = Lerp(minX + r, maxX - r, (float)rng.NextDouble());
                float py = Lerp(minY + r, maxY - r, (float)rng.NextDouble());
                float pz = Lerp(minZ + r, maxZ - r, (float)rng.NextDouble());

                float vx = Lerp(-6.5f, 6.5f, (float)rng.NextDouble());
                float vy = Lerp(-4.5f, 5.5f, (float)rng.NextDouble());
                float vz = Lerp(-6.5f, 6.5f, (float)rng.NextDouble());

                states[i] = new SphereInitialState
                {
                    Position = new Vector3(px, py, pz),
                    Velocity = new Vector3(vx, vy, vz),
                    Radius = r,
                    Mass = mass
                };
            }

            return states;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }
}
