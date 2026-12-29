using System;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Owns the capsule payload, its 8-by-8 bounding hierarchy and its GPU buffers.
    internal sealed class TrailGpuGeometry : IDisposable
    {
        // a segment is 5 float4: (a.xyz, ra), (b.xyz, rb), (fade a, fade b, density, firmness), (heat a, heat b, thin a, thin b), (soot a, soot b, speed a, speed b); TR_SEG_STRIDE in the shader
        private const int VectorsPerSegment = 5;
        private const int FanOut = 8;
        private const float BoundInflate = CapsuleTrail.Inflate + 0.05f;

        private readonly Vector4[] motion = new Vector4[CapsuleTrail.MaxSegments * 2];
        private ComputeBuffer motionBuffer;
        private readonly Vector4[] segments = new Vector4[CapsuleTrail.MaxSegments * VectorsPerSegment];
        private readonly Vector4[] chunks = new Vector4[CapsuleTrail.MaxSegments / FanOut];
        private readonly Vector4[] blocks = new Vector4[CapsuleTrail.MaxSegments / (FanOut * FanOut)];
        private readonly TrailSpatialIndex spatial = new TrailSpatialIndex();
        private ComputeBuffer segmentBuffer, chunkBuffer, blockBuffer;
        private ComputeBuffer spatialBuffer;

        public int Count { get; private set; }
        public int BlockCount => (Count + FanOut * FanOut - 1) / (FanOut * FanOut);
        public Vector3 Min { get; private set; }
        public Vector3 Max { get; private set; }

        public void Begin()
        {
            Count = 0;
            Min = Vector3.one * float.MaxValue;
            Max = Vector3.one * float.MinValue;
        }

        public void Add(Vector3 a, float ra, Vector3 b, float rb, Vector4 density, Vector4 heat, Vector4 look, Vector4 motionA, Vector4 motionB)
        {
            int start = Count * VectorsPerSegment;
            segments[start] = new Vector4(a.x, a.y, a.z, ra);
            segments[start + 1] = new Vector4(b.x, b.y, b.z, rb);
            segments[start + 2] = density;
            segments[start + 3] = heat;
            segments[start + 4] = look;
            motion[Count * 2] = motionA;
            motion[Count * 2 + 1] = motionB;
            Count++;

            Vector3 padA = Vector3.one * (ra * BoundInflate);
            Vector3 padB = Vector3.one * (rb * BoundInflate);
            Min = Vector3.Min(Min, Vector3.Min(a - padA, b - padB));
            Max = Vector3.Max(Max, Vector3.Max(a + padA, b + padB));
        }

        public void Upload(MaterialPropertyBlock properties, bool useMotion)
        {
            // The shader reads the real segment count; the unused tail of the final chunk needs no upload.
            int chunkCount = (Count + FanOut - 1) / FanOut;
            int blockCount = BlockCount;
            for (int c = 0; c < chunkCount; c++)
                chunks[c] = BoundChunk(c * FanOut, Mathf.Min((c + 1) * FanOut, Count));

            for (int b = 0; b < blockCount; b++)
            {
                int start = b * FanOut;
                int end = Mathf.Min(start + FanOut, chunkCount);
                Vector3 center = Vector3.zero;
                for (int c = start; c < end; c++) center += (Vector3)chunks[c];
                center /= end - start;
                float radius = 0f;
                for (int c = start; c < end; c++)
                    radius = Mathf.Max(radius, Vector3.Distance(center, chunks[c]) + chunks[c].w);
                blocks[b] = new Vector4(center.x, center.y, center.z, radius);
            }

            Upload(ref segmentBuffer, segments, Count * VectorsPerSegment);
            Upload(ref chunkBuffer, chunks, chunkCount);
            Upload(ref blockBuffer, blocks, blockCount);
            properties.SetBuffer("_TrSeg", segmentBuffer);
            properties.SetBuffer("_TrChunk", chunkBuffer);
            properties.SetBuffer("_TrBlock", blockBuffer);
            properties.SetInt("_TrSegCount", Count);
            properties.SetInt("_TrChunkCount", chunkCount);
            properties.SetInt("_TrBlockCount", blockCount);
            if (useMotion) Upload(ref motionBuffer, motion, Count * 2);
            properties.SetBuffer("_TrMotion", useMotion ? motionBuffer : segmentBuffer);
            properties.SetFloat("_TrMotionEnabled", useMotion ? 1f : 0f);
            int spatialCount = SmokeTuning.TrailSpatialIndex && blockCount >= 8
                ? spatial.Build(blocks, blockCount)
                : 0;
            // Bind a valid buffer even when the shader takes the short-trail fallback.
            if (spatialCount > 0)
                Upload(ref spatialBuffer, spatial.Data, spatialCount * 2);
            properties.SetBuffer("_TrSpatial", spatialCount > 0 ? spatialBuffer : blockBuffer);
            properties.SetInt("_TrSpatialCount", spatialCount);
        }

        // Distance to the nearest smoke, capped at the range the resolution selector uses.
        public float Distance(Vector3 p, float maxDistance)
        {
            float best = maxDistance;
            int chunkCount = (Count + FanOut - 1) / FanOut;
            for (int c = 0; c < chunkCount; c++)
            {
                Vector4 bound = chunks[c];
                // The uploaded sphere contains the inflated capsules. Leave room for float rounding at its edge.
                float reach = bound.w + best + Mathf.Max(0.01f, bound.w * 1e-5f);
                if ((p - (Vector3)bound).sqrMagnitude > reach * reach) continue;

                int end = Mathf.Min((c + 1) * FanOut, Count);
                for (int s = c * FanOut; s < end; s++)
                {
                    int index = s * VectorsPerSegment;
                    float distance = SegmentDistance(p, segments[index], segments[index + 1]);
                    if (distance <= 0f) return 0f;
                    best = Mathf.Min(best, distance);
                }
            }
            return best;
        }

        // marks what the smoke hides, seen from 'eye' along three unit axes (all in the frame of the trail); tanX, tanY: half of the field of view
        public void Cover(ScreenCover cover, Vector3 eye, Vector3 right, Vector3 up, Vector3 ahead, float tanX, float tanY)
        {
            for (int s = 0; s < Count; s++)
            {
                Vector4 a = segments[s * VectorsPerSegment], b = segments[s * VectorsPerSegment + 1];
                int parts = Mathf.Clamp(Mathf.CeilToInt(((Vector3)(b - a)).magnitude / Mathf.Max(a.w + b.w, 0.1f)), 1, 12);
                for (int i = 0; i <= parts; i++)
                {
                    Vector4 at = Vector4.Lerp(a, b, i / (float)parts);
                    Vector3 to = (Vector3)at - eye; float r = at.w * CapsuleTrail.Inflate, z = Vector3.Dot(to, ahead);
                    if (z < -r) continue;
                    if (to.sqrMagnitude < r * r) { cover.Disc(0f, 0f, 9f, 9f); return; }      // the eye is in the smoke
                    z = Mathf.Max(z, 0.3f * r);
                    cover.Disc(Vector3.Dot(to, right) / (z * tanX), Vector3.Dot(to, up) / (z * tanY), r / (z * tanX), r / (z * tanY));
                }
            }
        }

        // to the surface of one capsule (xyz = end, w = radius there); negative inside
        internal static float SegmentDistance(Vector3 p, Vector4 a, Vector4 b)
        {
            Vector3 pa = p - (Vector3)a, ab = (Vector3)b - (Vector3)a;
            float h = Mathf.Clamp01(Vector3.Dot(pa, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            return (pa - ab * h).magnitude - Mathf.Lerp(a.w, b.w, h) * BoundInflate;
        }

        private Vector4 BoundChunk(int start, int end)
        {
            Vector3 center = Vector3.zero;
            for (int s = start; s < end; s++)
            {
                int index = s * VectorsPerSegment;
                center += (Vector3)segments[index];
                center += (Vector3)segments[index + 1];
            }
            center /= 2 * (end - start);

            float radius = 0f;
            for (int s = start; s < end; s++)
            {
                int index = s * VectorsPerSegment;
                Vector4 a = segments[index], b = segments[index + 1];
                radius = Mathf.Max(radius, Vector3.Distance(center, a) + a.w * BoundInflate);
                radius = Mathf.Max(radius, Vector3.Distance(center, b) + b.w * BoundInflate);
            }
            return new Vector4(center.x, center.y, center.z, radius);
        }

        private static void Upload(ref ComputeBuffer buffer, Vector4[] values, int count)
        {
            if (buffer == null || buffer.count < count)
            {
                Release(ref buffer);
                buffer = new ComputeBuffer(Mathf.NextPowerOfTwo(Mathf.Max(count, 64)), 16);
            }
            buffer.SetData(values, 0, 0, count);
        }

        private static void Release(ref ComputeBuffer buffer)
        {
            if (buffer == null) return;
            buffer.Release();
            buffer = null;
        }

        public void Dispose()
        {
            Release(ref segmentBuffer);
            Release(ref chunkBuffer);
            Release(ref blockBuffer);
            Release(ref spatialBuffer);
            Release(ref motionBuffer);
        }
    }
}
