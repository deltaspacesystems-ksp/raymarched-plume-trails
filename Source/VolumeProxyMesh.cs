using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Both volume shaders need only positions. Build the shared mesh directly so
    // creating the first plume cannot add a temporary collider at the flight origin.
    internal static class VolumeProxyMesh
    {
        private static Mesh cube;

        public static Mesh Cube
        {
            get
            {
                if (cube != null) return cube;
                cube = new Mesh
                {
                    name = "PlumeTrails volume proxy",
                    vertices = new[]
                    {
                        new Vector3(-0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f, -0.5f),
                        new Vector3( 0.5f,  0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f),
                        new Vector3(-0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f,  0.5f),
                        new Vector3( 0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f)
                    },
                    triangles = new[]
                    {
                        0, 2, 1, 0, 3, 2,
                        4, 5, 6, 4, 6, 7,
                        0, 4, 7, 0, 7, 3,
                        1, 2, 6, 1, 6, 5,
                        0, 1, 5, 0, 5, 4,
                        3, 7, 6, 3, 6, 2
                    },
                    bounds = new Bounds(Vector3.zero, Vector3.one)
                };
                cube.UploadMeshData(true);
                return cube;
            }
        }
    }
}
