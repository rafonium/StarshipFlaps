using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarshipFlaps
{
    /// <summary>
    /// Global cache of Z-reflected (S_z = diag(1, 1, -1)) positive-winding GPU meshes.
    /// Shared across all mirrored symmetry flaps on every vessel so symmetric left/right flaps
    /// incur zero duplicate GPU mesh allocations and render exact tangent-space normal maps
    /// in both Stock and Deferred (zzz_Deferred) renderers.
    /// </summary>
    internal static class StarshipFlapMirrorCache
    {
        private static readonly Dictionary<int, Mesh> Cache = new Dictionary<int, Mesh>(16);
        private static readonly Dictionary<int, Mesh> MirroredToOriginal = new Dictionary<int, Mesh>(16);

        /// <summary>
        /// If <paramref name="mesh"/> is a cached Z-mirrored clone, returns its unmodified original
        /// source mesh; otherwise returns <paramref name="mesh"/> unchanged. Prevents clone pollution
        /// if a mirrored part is duplicated without going through prefab lookup.
        /// </summary>
        public static Mesh UnwrapOriginal(Mesh mesh)
        {
            if (mesh != null && MirroredToOriginal.TryGetValue(mesh.GetInstanceID(), out Mesh orig) && orig != null)
            {
                return orig;
            }
            return mesh;
        }

        /// <summary>
        /// Returns a cached positive-winding Z-reflected clone of <paramref name="source"/>.
        /// Mirrors vertices, normals, and tangents across the local X-Y plane (Z -> -Z),
        /// reverses triangle winding to maintain positive outward scale, and negates tangent.w
        /// so tangent-space normal maps stay physically exact.
        /// </summary>
        public static Mesh GetOrCreateMirroredZ(Mesh source)
        {
            if (source == null)
            {
                return null;
            }

            source = UnwrapOriginal(source);
            int key = source.GetInstanceID();
            if (Cache.TryGetValue(key, out Mesh cached) && cached != null)
            {
                return cached;
            }

            if (!source.isReadable)
            {
                Debug.LogWarning("[StarshipFlaps] Mesh '" + source.name + "' is not readable; cannot create Z-mirrored reflection.");
                return source;
            }

            var dst = new Mesh
            {
                name = source.name + "_MirroredZ",
                indexFormat = source.indexFormat
            };

            Vector3[] srcVerts = source.vertices;
            int vCount = srcVerts.Length;
            var dstVerts = new Vector3[vCount];
            for (int i = 0; i < vCount; i++)
            {
                Vector3 v = srcVerts[i];
                dstVerts[i] = new Vector3(v.x, v.y, -v.z);
            }
            dst.vertices = dstVerts;

            Vector3[] srcNorms = source.normals;
            if (srcNorms != null && srcNorms.Length == vCount)
            {
                var dstNorms = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    Vector3 n = srcNorms[i];
                    dstNorms[i] = new Vector3(n.x, n.y, -n.z).normalized;
                }
                dst.normals = dstNorms;
            }

            Vector4[] srcTans = source.tangents;
            if (srcTans != null && srcTans.Length == vCount)
            {
                var dstTans = new Vector4[vCount];
                for (int i = 0; i < vCount; i++)
                {
                    Vector4 t = srcTans[i];
                    // Mirroring Z reverses coordinate handedness, so negate w for exact bitangent orientation.
                    dstTans[i] = new Vector4(t.x, t.y, -t.z, -t.w);
                }
                dst.tangents = dstTans;
            }

            dst.uv = source.uv;
            if (source.uv2 != null && source.uv2.Length == vCount)
            {
                dst.uv2 = source.uv2;
            }
            if (source.colors32 != null && source.colors32.Length == vCount)
            {
                dst.colors32 = source.colors32;
            }

            int subCount = source.subMeshCount;
            dst.subMeshCount = subCount;
            for (int s = 0; s < subCount; s++)
            {
                int[] tris = source.GetTriangles(s);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int tmp = tris[t + 1];
                    tris[t + 1] = tris[t + 2];
                    tris[t + 2] = tmp;
                }
                dst.SetTriangles(tris, s);
            }

            dst.RecalculateBounds();
            Cache[key] = dst;
            MirroredToOriginal[dst.GetInstanceID()] = source;
            return dst;
        }
    }
}
