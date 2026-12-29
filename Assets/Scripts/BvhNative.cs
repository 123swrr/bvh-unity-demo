using System;
using System.Runtime.InteropServices;

namespace BvhDemo
{
    public enum BvhAlgorithm
    {
        BruteForce = 0,
        PointerBVH = 1,
        FlatMedian = 2,
        FlatSAH = 3,
        FlatBinnedSAH = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BvhVec3
    {
        public float x;
        public float y;
        public float z;

        public BvhVec3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public UnityEngine.Vector3 ToUnity() => new UnityEngine.Vector3(x, y, z);
        public static BvhVec3 FromUnity(UnityEngine.Vector3 v) => new BvhVec3(v.x, v.y, v.z);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BvhAabb
    {
        public float min_x;
        public float min_y;
        public float min_z;
        public float max_x;
        public float max_y;
        public float max_z;

        public BvhAabb(UnityEngine.Vector3 min, UnityEngine.Vector3 max)
        {
            min_x = min.x;
            min_y = min.y;
            min_z = min.z;
            max_x = max.x;
            max_y = max.y;
            max_z = max.z;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BvhSphereBody
    {
        public BvhVec3 position;
        public BvhVec3 velocity;
        public float radius;
        public float inv_mass;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BvhContact
    {
        public int a;
        public int b;
        public BvhVec3 normal;
        public float penetration;
        public BvhVec3 point;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BvhPhysConfig
    {
        public BvhVec3 gravity;
        public float restitution;
        public float slop;
        public float correction_percent;
        public BvhAabb world_bounds;
        public int algo;
        public int max_leaf_size;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BvhPhysStepStats
    {
        public double broadphase_ms;
        public double narrowphase_ms;
        public double solver_ms;
        public int candidate_pairs;
        public int contact_count;
        public int node_count;
        public int leaf_count;
        public int max_depth;
        public int node_size_bytes;

        public double TotalMs => broadphase_ms + narrowphase_ms + solver_ms;
    }

    /// <summary>
    /// bvh_broadphase.dll 的 P/Invoke 绑定层（对应 include/c_api.h v2）。
    /// </summary>
    public static class BvhNative
    {
        private const string DllName = "bvh_broadphase";
        public const int ExpectedAbiVersion = 2;

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_abi_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr bvh_phys_create();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void bvh_phys_destroy(IntPtr world);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void bvh_phys_clear(IntPtr world);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_phys_set_config(IntPtr world, ref BvhPhysConfig config);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_phys_add_body(IntPtr world, ref BvhSphereBody body);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_phys_body_count(IntPtr world);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_phys_step(IntPtr world, float dt, out BvhPhysStepStats outStats);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_phys_get_bodies(IntPtr world, [Out] BvhSphereBody[] outBodies, int maxBodies);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int bvh_phys_get_contacts(IntPtr world, [Out] BvhContact[] outContacts, int maxContacts);
    }
}
