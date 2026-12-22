using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Group by spatial proximity independently of the vessel's light/heat groups.
    // Membership, not enumeration order, identifies a mature smoke chain.
    internal sealed class TrailMergeGroups
    {
        private sealed class Group
        {
            public readonly List<EngineSample> members = new List<EngineSample>();
            public int key;
            public Vector3d positionOffset;
            public Vector3 direction;
            public float nozzleRadius, jetSpeed, jetStart, jetStop, mixingLoss, push;     // the common jet: the average of the members' (the column flies where they flew)
            public float density, volume, expandedVolume, persistence;
            public Vector3 nozzleCentre;                 // of the members' nozzles
            public float handoff, memberEnd, enclose;    // s, s, m (see TrailJet and CapsuleTrail.TrailMotion)
            public PlumeKind kind;

            public void Reset()
            {
                members.Clear();
                key = 0;
                positionOffset = Vector3d.zero;
                direction = nozzleCentre = Vector3.zero;
                handoff = memberEnd = enclose = 0f;
                nozzleRadius = jetSpeed = jetStart = jetStop = mixingLoss = push = 0f;
                density = volume = expandedVolume = persistence = 0f;
                kind = PlumeKind.None;
            }
        }

        private static readonly Comparison<EngineSample> NozzleOrder = (a, b) => a.nozzleId.CompareTo(b.nozzleId);
        private readonly List<EngineSample> candidates = new List<EngineSample>();
        private readonly List<Group> clusters = new List<Group>();
        private readonly Stack<Group> pool = new Stack<Group>();
        private Dictionary<int, Group> previousByNozzle = new Dictionary<int, Group>();
        private Dictionary<int, Group> currentByNozzle = new Dictionary<int, Group>();
        private readonly HashSet<int> retainedKeys = new HashSet<int>();

        public void Update(List<EngineSample> samples, CapsuleTrail trail, float relativeAir, ref int nextKey)
        {
            // The previous dictionary still owns its group objects until the new
            // partition has been matched. Only return retired objects afterwards.
            candidates.Clear();
            for (int i = 0; i < samples.Count && SmokeTuning.NewTrailMergeNozzles; i++)
                if (samples[i].TrailDensity >= 0.02f) candidates.Add(samples[i]);
            candidates.Sort(NozzleOrder);

            clusters.Clear();
            int lastId = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                EngineSample nozzle = candidates[i];
                if (i > 0 && nozzle.nozzleId == lastId) continue;
                lastId = nozzle.nozzleId;

                Group previous;
                previousByNozzle.TryGetValue(nozzle.nozzleId, out previous);
                Group target = null;
                for (int c = 0; c < clusters.Count; c++)
                {
                    Group candidate = clusters[c];
                    if (!Fits(nozzle, candidate, previous)) continue;
                    target = candidate;
                    break;
                }
                if (target == null)
                {
                    target = pool.Count > 0 ? pool.Pop() : new Group();
                    clusters.Add(target);
                }
                target.members.Add(nozzle);
            }

            retainedKeys.Clear();
            currentByNozzle.Clear();
            foreach (Group group in clusters)
            {
                if (group.members.Count < 2) continue;
                Group previous;
                previousByNozzle.TryGetValue(group.members[0].nozzleId, out previous);
                if (SameMembers(group, previous))
                {
                    group.key = previous.key;
                    retainedKeys.Add(group.key);
                }
                else
                {
                    group.key = nextKey++;
                    // the column of the old group goes on in the new one (engines all off leave no old group: that gap stays)
                    foreach (EngineSample nozzle in group.members)
                    {
                        if (!previousByNozzle.TryGetValue(nozzle.nozzleId, out previous)) continue;
                        trail.Continue(previous.key, group.key);
                        break;
                    }
                }

                foreach (EngineSample nozzle in group.members)
                    currentByNozzle.Add(nozzle.nozzleId, group);
                ResolveHandoff(group, relativeAir);
            }

            // Visit each old group once, using its first member as the owner.
            foreach (KeyValuePair<int, Group> entry in previousByNozzle)
            {
                Group group = entry.Value;
                if (group.members.Count == 0 || group.members[0].nozzleId != entry.Key) continue;
                if (!retainedKeys.Contains(group.key)) trail.EndChain(group.key, "the group of nozzles changed");
                group.Reset();
                pool.Push(group);
            }

            // Singletons are never published to the nozzle map.
            foreach (Group group in clusters)
                if (group.members.Count == 1)
                {
                    group.Reset();
                    pool.Push(group);
                }

            Dictionary<int, Group> retired = previousByNozzle;
            previousByNozzle = currentByNozzle;
            currentByNozzle = retired;
            currentByNozzle.Clear();
        }

        // when the strands become one column: the latest of the members, each against its nearest neighbour
        private static void ResolveHandoff(Group group, float relativeAir)
        {
            group.nozzleCentre = Vector3.zero;
            foreach (EngineSample member in group.members) group.nozzleCentre += member.position;
            group.nozzleCentre /= group.members.Count;
            group.handoff = 0f;
            foreach (EngineSample member in group.members)
            {
                float nearest = float.MaxValue;
                foreach (EngineSample other in group.members)
                    if (other.nozzleId != member.nozzleId) nearest = Mathf.Min(nearest, (other.position - member.position).sqrMagnitude);
                float radius = Mathf.Clamp(member.nozzleDiameter * 0.5f, 0.2f, 8f);
                TrailJet jet = TrailJet.Make(radius, member.isp > 1f ? member.isp * 9.80665f : 2500f, 0f, relativeAir);
                group.handoff = Mathf.Max(group.handoff, jet.HandoffAge(Mathf.Sqrt(nearest), 1.65f * radius));
            }
            group.memberEnd = TrailJet.MemberEndAge(group.handoff);
        }

        private bool Fits(EngineSample nozzle, Group group, Group previous)
        {
            foreach (EngineSample member in group.members)
            {
                Group previousMember;
                previousByNozzle.TryGetValue(member.nozzleId, out previousMember);
                float reach = Mathf.Max(6f, 1.5f * (nozzle.nozzleDiameter + member.nozzleDiameter));
                bool together = previous != null && previousMember == previous;
                if (together) reach *= 1.25f;
                // nozzles pointing apart (over 20 degrees; 25 for a pair already together) throw their smoke apart: no common column
                if (Vector3.Dot(nozzle.forward.normalized, member.forward.normalized) < (together ? 0.906f : 0.940f)) return false;
                // Every pair has to fit. A row of nozzles cannot bridge two distant clusters.
                if ((member.position - nozzle.position).sqrMagnitude > reach * reach) return false;
            }
            return true;
        }

        private static bool SameMembers(Group group, Group previous)
        {
            if (previous == null || group.members.Count != previous.members.Count) return false;
            for (int i = 0; i < group.members.Count; i++)
                if (group.members[i].nozzleId != previous.members[i].nozzleId) return false;
            return true;
        }

        // a grouped nozzle gets the age window of its strand written into its motion
        public bool AddSample(int nozzleId, PlumeKind kind, Vector3 position, ref CapsuleTrail.TrailMotion motion, float density, float radius)
        {
            Group group;
            if (!previousByNozzle.TryGetValue(nozzleId, out group)) return false;
            float volume = radius * radius * radius;
            group.volume += volume;
            // Accumulate short offsets so the common column stays stable across origin shifts.
            group.positionOffset += ((Vector3d)position - (Vector3d)group.nozzleCentre) * volume;
            group.direction += motion.direction * volume;
            group.nozzleRadius += motion.jet.nozzleRadius * volume;
            group.jetSpeed += motion.jet.speed * volume;
            group.jetStart += motion.jet.startRadius * volume;
            group.jetStop += motion.jet.stopRadius * volume;
            group.mixingLoss += motion.jet.mixingLoss * volume;
            group.push += motion.push * volume;
            motion.window = group.memberEnd;
            // how far from the middle this strand reaches when the column takes over: the column is at least that wide
            foreach (EngineSample member in group.members)
                if (member.nozzleId == nozzleId)
                    group.enclose = Mathf.Max(group.enclose, (member.position - group.nozzleCentre).magnitude + radius + motion.jet.Growth(group.handoff) * motion.push);
            group.density += density * volume;
            float spread = SmokeTuning.TrailSpread(kind);
            group.expandedVolume += spread * spread * spread;
            float persistence = SmokeTuning.TrailPersistence(kind);
            if (persistence > group.persistence)
            {
                group.kind = kind;
                group.persistence = persistence;
            }
            return true;
        }

        public void Emit(CapsuleTrail trail, CelestialBody body)
        {
            foreach (Group group in clusters)
            {
                if (group.volume <= 0f) continue;
                float radius = Mathf.Pow(group.volume, 1f / 3f);
                float expansionScale = Mathf.Min(1f, Mathf.Pow(group.expandedVolume, 1f / 3f)) /
                    Mathf.Max(SmokeTuning.TrailSpread(group.kind), 0.01f);
                float invVolume = 1f / group.volume;
                CapsuleTrail.TrailMotion motion = default(CapsuleTrail.TrailMotion);
                motion.direction = group.direction.normalized;
                motion.jet.nozzleRadius = group.nozzleRadius * invVolume;
                motion.jet.speed = group.jetSpeed * invVolume;
                motion.jet.startRadius = group.jetStart * invVolume;
                motion.jet.stopRadius = group.jetStop * invVolume;
                motion.jet.mixingLoss = group.mixingLoss * invVolume;
                motion.push = group.push * invVolume;
                motion.window = group.handoff;
                motion.enclose = group.enclose;
                Vector3 position = (Vector3)((Vector3d)group.nozzleCentre + group.positionOffset * invVolume);
                trail.Push(group.key, body, position, radius, group.density * invVolume,
                    false, radius, motion, group.kind, CapsuleTrail.TrailPhase.Group, expansionScale);
            }
        }
    }
}
