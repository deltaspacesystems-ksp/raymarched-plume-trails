using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Stackless tree over the existing block spheres. Leaves retain original
    // block IDs so shader blending still evaluates the capsules in the same order.
    internal sealed class TrailSpatialIndex
    {
        private const int Capacity = CapsuleTrail.MaxSegments / 64;
        private const float BoundsPadding = 0.01f;
        private readonly int[] order = new int[Capacity];
        private readonly BlockComparer comparer = new BlockComparer();
        private int count;
        public Vector4[] Data { get; } = new Vector4[(2 * Capacity - 1) * 2];

        private sealed class BlockComparer : IComparer<int>
        {
            public Vector4[] Blocks;
            public int Axis;

            public int Compare(int a, int b)
            {
                int comparison = Blocks[a][Axis].CompareTo(Blocks[b][Axis]);
                return comparison != 0 ? comparison : a.CompareTo(b);
            }
        }

        public int Build(Vector4[] blocks, int blockCount)
        {
            if (blockCount < 1 || blockCount > Capacity) return 0;
            count = 0;
            comparer.Blocks = blocks;
            for (int i = 0; i < blockCount; i++) order[i] = i;
            BuildBranch(blocks, 0, blockCount);
            return count;
        }

        private void BuildBranch(Vector4[] blocks, int start, int length)
        {
            int node = count++;
            Vector3 min = Vector3.one * float.MaxValue;
            Vector3 max = Vector3.one * float.MinValue;
            Vector3 minCenter = min, maxCenter = max;

            for (int i = start; i < start + length; i++)
            {
                Vector4 block = blocks[order[i]];
                Vector3 center = block;
                Vector3 pad = Vector3.one * (block.w + BoundsPadding);
                min = Vector3.Min(min, center - pad);
                max = Vector3.Max(max, center + pad);
                minCenter = Vector3.Min(minCenter, center);
                maxCenter = Vector3.Max(maxCenter, center);
            }

            int blockId = -1;
            if (length == 1)
            {
                blockId = order[start];
            }
            else
            {
                Vector3 span = maxCenter - minCenter;
                comparer.Axis = span.x >= span.y && span.x >= span.z ? 0 : span.y >= span.z ? 1 : 2;
                Array.Sort(order, start, length, comparer);
                int leftLength = length / 2;
                BuildBranch(blocks, start, leftLength);
                BuildBranch(blocks, start + leftLength, length - leftLength);
            }

            // The subtree ends at count. A ray that misses this box can jump
            // directly to the following sibling (or to the end of the tree).
            Data[node * 2] = new Vector4(min.x, min.y, min.z, count);
            Data[node * 2 + 1] = new Vector4(max.x, max.y, max.z, blockId);
        }
    }
}
