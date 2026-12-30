using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // THE NEW CORE OF THE TRAIL: a list of nodes, drawn as capsules by TrailCapsules.shader. No particles, no per-puff physics:
    //   - a node is a point of the track of an emitter (body-fixed, in double precision: the floating origin, the Krakensbane and the rotation of the planet cannot
    //     touch it), with the radius it was born with, its time and the density of the smoke there
    //   - everything else is a function of the AGE: the radius grows from the radius of the nozzle to a large end radius, the smoke fades at the end of its life
    //   - consecutive nodes of one chain are the two ends of a capsule
    // The renderer only needs the capsules and three levels of bounding spheres (blocks of 8 chunks of 8 segments).
    public sealed class CapsuleTrail
    {
        public static Shader TrailShader;

        public const int MaxSegments = 4096;
        private const string PhysicalTrailKeyword = "RPT_TRAIL_PHYSICAL";
        private const string SingleBlockTrailKeyword = "RPT_TRAIL_PHYSICAL_SINGLE_BLOCK";
        // the shader inflates every capsule by this much and lets the noise decide where the smoke ends inside it: the lobes then stand OUT of the base
        // cone (at 1.3 the edge of the capsule was the edge of the smoke: straight, "cut" sides)
        public const float Inflate = 1.6f;           // 64 blocks x 8 chunks x 8 segments (the shader keeps a 64 bit mask of blocks)
        internal enum TrailPhase { Independent, Nozzle, Group }
        private struct Node { public Vector3d rel; public float r0; public float t; public float dens; public int chain; public Vector3d jetDir; public TrailJet jet; public float jetPush; public PlumeKind kind; public TrailPhase phase; public float expansionScale; public float window; public float enclose; public float openFrom, openWay, openSpeed; public Vector3 wind; public float shear; public float stay; public float radius, was; public bool skip; }      // the last three by AgeNodes: the radius this frame and the one before, and whether the node is left out

        // how the smoke leaves its nozzle: the direction (world) and the jet that carries it on (see TrailJet); push scales the jet (0 = the smoke stays where it is born)
        // window (s): a strand of one nozzle in a group is drawn up to this age, the common column of a group from this age on (0 for a lone nozzle);
        // enclose (m, column only): never thinner than this, so the column takes in all its strands where it takes over
        internal struct TrailMotion { public Vector3 direction; public TrailJet jet; public float push, window, enclose, openFrom, openWay, openSpeed; }

        private static CapsuleTrail instance;

        // what the shadow maps draw: the material, the block that holds the segment buffers, and how many segments there are this frame
        internal bool TryGetShadowInput(out Material material, out MaterialPropertyBlock block, out int count)
        {
            material = mat; block = mb; count = geometry.Count;
            return mr != null && mat != null && count > 0 && SmokeRenderRegistry.Active.Contains(mr);
        }
        public static CapsuleTrail Instance { get { if (instance == null) instance = new CapsuleTrail(); return instance; } }

        // every node, chain by chain and by age. An array read by reference, not a List: a node is 200 bytes and a List copies it at every look (it took 4 ms a frame)
        private Node[] nodes = new Node[256];
        private int nodeCount;
        private struct EvaluatedNode
        {
            public bool valid;
            public Vector3 position;
            public float open;                          // the share of the opening along the flame (OpenAlongFlame): radius and dens are those of the open smoke
            public float radius, fade, dens, firm;      // firm: 1 = the crisp edge, toward 0 = blurred (smoke that the wind has pulled apart)
            public float heat;                          // 1 = glows like the flame it comes out of, 0 = smoke (HeatAt)
            public float soot;                          // 0 = white smoke, 1 = black: what the engine type leaves, thinning out with age (SootAt)
            public Vector4 motion;
        }
        private EvaluatedNode[] evaluatedNodes = new EvaluatedNode[0];
        private readonly Dictionary<int, Node> latestNode = new Dictionary<int, Node>();
        private readonly Dictionary<int, Node> liveTipOf = new Dictionary<int, Node>();
        private CelestialBody body;
        private readonly Vector4[] sunByHeight = new Vector4[8];      // the size of _TrSunH in the shader
        private Vector4 dusk;
        private Vector3d anchor;                          // the origin of the trail frame, body-fixed
        private bool haveAnchor;
        private int nextChain = 1;
        private readonly Dictionary<int, int> chainOf = new Dictionary<int, int>();       // emitter id -> the chain it is on
        // THE LIVE HEAD of a chain, refreshed on physics ticks by its emitter: the newest node lags behind the emission point (a node is laid only every 0.45 radius), and a
        // bare chain ended in a round cap hanging under the flame. The head draws (1) the link from the newest node to the emission point and (2) the ROOT: from inside the
        // flame (toward the nozzle) down to the emission point, as wide as the flame there and growing to the start radius, its density rising from nothing - the smoke
        // comes OUT of the flame instead of starting as a ball below it.
        public const int HeadPoints = 7;              // the root: 6 capsules along the bent jet, from the nozzle to the emission point
        private sealed class Head
        {
            public readonly Vector3d[] pts = new Vector3d[HeadPoints];
            public Transform nozzle;
            public QuaternionD nozzleRotation;
            public int n, renderedCount, renderedFrame = -2;
            public float rRoot, rTip, dens, openFrom;      // openFrom: see OpenAlongFlame
            public bool flame;                                  // a flame (Waterfall / Avalanche) burns here: the smoke grows OUT of it from nothing, instead of lying over it
            public float renderedRootRadius, renderedTipRadius;
            private Vector3d renderedNozzle, renderedFirst;

            // Only widening for the link to the wake.
            public Vector4 MotionAt(float radius, float previousRadius, int frame)
            {
                if (renderedFrame != frame - 1 || renderedCount != n)
                    return PackMotion(1f);
                return PackMotion(previousRadius / Mathf.Max(radius, 0.01f));
            }

            public Vector4 RootMotionAt(float radius, float previousRadius, int frame, Vector3d[] root, int index)
            {
                Vector4 motion = MotionAt(radius, previousRadius, frame);
                // Reproject the part attached to the nozzle. Farther along the root
                // the pattern is anchored to the body, like the rest of the trail.
                if (index > 1 || nozzle == null || renderedFrame != frame - 1 || renderedCount != n) return motion;
                Vector3 shift = (Vector3)((index == 0 ? renderedNozzle : renderedFirst) - root[index]);
                return new Vector4(shift.x, shift.y, shift.z, motion.w);
            }

            public void Remember(int frame, float tipRadius, Vector3d[] root)
            {
                renderedCount = n;
                renderedFrame = frame;
                renderedRootRadius = rRoot;
                renderedTipRadius = tipRadius;
                renderedNozzle = root[0];
                renderedFirst = n > 1 ? root[1] : root[0];
            }
        }
        private readonly Dictionary<int, Head> heads = new Dictionary<int, Head>();
        private readonly Vector3d[] renderedHead = new Vector3d[HeadPoints];

        private struct EmissionStamp
        {
            public readonly float time, step;

            public EmissionStamp(float time, float step)
            {
                this.time = time;
                this.step = step;
            }

            public bool Expired(float now, float currentStep, float timeout)
            {
                // A step change can leave either side of the gap on the longer interval.
                return now - time > Mathf.Max(timeout, 2f * Mathf.Max(step, currentStep));
            }
        }

        private readonly Dictionary<int, EmissionStamp> lastPush = new Dictionary<int, EmissionStamp>();

        private GameObject go;
        private MeshRenderer mr;
        private Material mat;
        private string activeTrailKeyword;
        private readonly MaterialPropertyBlock mb = new MaterialPropertyBlock();
        private readonly List<int> deadEmitters = new List<int>();
        private readonly MaterialPropertyBlock lookBlock = new MaterialPropertyBlock();
        private readonly TrailGpuGeometry geometry = new TrailGpuGeometry();
        private float lookStamp = -10f;
        private Color lookSky, lookGnd, lookSun, lookShadow, lookSunRaw;

        public int NodeCount { get { return nodeCount; } }

        // for the light measurement: places spread evenly over the nodes of the trail on this body (where the smoke was born: it has moved some metres
        // since, which does not matter to the light of clouds), and the colours the trail is lit with now
        internal int SampleNodes(CelestialBody on, Vector3[] world, float[] ages)
        {
            if (body == null || body != on || nodeCount == 0) return 0;
            int count = Mathf.Min(world.Length, nodeCount);
            QuaternionD rot = Rot(body);
            for (int i = 0; i < count; i++)
            {
                Node n = nodes[count == 1 ? 0 : (int)((long)i * (nodeCount - 1) / (count - 1))];
                world[i] = (Vector3)(body.position + rot * n.rel);
                ages[i] = Time.time - n.t;
            }
            return count;
        }

        internal void LightColours(out Color sunRaw, out Color sky, out Color ground) { sunRaw = lookSunRaw; sky = lookSky; ground = lookGnd; }

        internal static QuaternionD Rot(CelestialBody b) { return (QuaternionD)b.bodyTransform.rotation; }

        // the track of one emitter: a new node (when it has moved enough), at the world position of its nozzle
        // 1 = full smoke, 0 = none: the thinning of the trail with altitude (the air is where smoke persists; high up the exhaust is a plume, not a trail)
        public static float AltitudeFade(CelestialBody b, Vector3 world)
        {
            float end = SmokeTuning.NewTrailEndAltitude * 1000f;
            if (end <= 0f || b == null) return 1f;
            float len = Mathf.Clamp(SmokeTuning.NewTrailFadeLength * 1000f, 1f, end);
            float alt = (float)b.GetAltitude((Vector3d)world);
            if (b.ocean && alt < 0f) return Mathf.InverseLerp(-40f, -15f, alt);       // an engine deep under water leaves no smoke; near the surface it comes out on it
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((alt - (end - len)) / len));
        }

        internal void Push(int emitterId, CelestialBody b, Vector3 world, float radius, float density, bool newChain, float startRadius = -1f, TrailMotion motion = default(TrailMotion), PlumeKind kind = PlumeKind.Solid, TrailPhase phase = TrailPhase.Independent, float expansionScale = 1f)
        {
            if (b == null) return;
            // seen in game: a place 263 km under the ground. One such node stretches the box of the whole trail through the planet (written as a "not above"
            // test so that a position that is not a number is refused too)
            double altitude = b.GetAltitude((Vector3d)world);
            if (!(altitude > -5000.0))
            {
                if (Time.unscaledTime >= nextBadPlaceLog)
                {
                    nextBadPlaceLog = Time.unscaledTime + 5f;
                    Debug.LogWarning(string.Format("[PlumeTrails] refused a smoke position under the ground: altitude {0:F0} m, emitter {1}, {2}, {3}, active vessel {4}",
                        altitude, emitterId, kind, phase, FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.vesselName : "none"));
                }
                EndChain(emitterId, "position under the ground");
                return;
            }
            float altFade = AltitudeFade(b, world);
            if (altFade < 0.02f) { EndChain(emitterId, "above the end altitude"); return; }
            density *= altFade;
            if (body != b) { Clear(); body = b; }
            if (SmokeTuning.NewTrail && TrailShader != null) Ensure();
            QuaternionD toBody = QuaternionD.Inverse(Rot(b));
            Vector3d rel = toBody * ((Vector3d)world - b.position);
            // with no smoke left the origin moves here: floats lose their millimetres far from it (while there is smoke the noise is tied to it)
            if (!haveAnchor || nodeCount == 0) { anchor = rel; haveAnchor = true; }
            float now = Time.time;
            float step = TimeWarp.fixedDeltaTime;
            int chain;
            EmissionStamp lastEmission;
            if (chainOf.TryGetValue(emitterId, out chain) &&
                (newChain || (lastPush.TryGetValue(chain, out lastEmission) && lastEmission.Expired(now, step, 0.5f))))
                EndChain(emitterId, newChain ? "new emission chain" : "emission resumed after a gap");

            if (!chainOf.TryGetValue(emitterId, out chain))
            {
                chain = nextChain++;
                chainOf.Add(emitterId, chain);
                bornAt[emitterId] = now;
                TrailDump.Event("new chain," + chain + ",emitter " + emitterId + "," + phase);
            }
            lastPush[chain] = new EmissionStamp(now, step);

            float spread, weatherDens, stay;
            WeatherAt(rel, out spread, out weatherDens, out stay);
            Node sample = new Node
            {
                rel = rel,
                wind = body.atmosphere ? WindAt(rel) * Mathf.Clamp01((float)((body.atmosphereDepth - (rel.magnitude - body.Radius)) / (0.3 * body.atmosphereDepth))) : Vector3.zero,
                shear = !body.atmosphere ? 0f : 0.35f + 1.3f * Smooth1D((float)(rel.magnitude / 170.0), 41),      // how fast this stretch comes apart: turbulence is patchy
                r0 = startRadius > 0f ? startRadius : StartRadius(radius),
                t = now,
                dens = density * weatherDens,
                stay = stay,
                chain = chain,
                jetDir = motion.push > 0f ? toBody * (Vector3d)motion.direction.normalized : Vector3d.zero,
                jet = motion.jet,
                jetPush = Mathf.Max(motion.push, 0f),
                window = motion.window,
                enclose = motion.enclose,
                openFrom = motion.openFrom,
                openWay = motion.openWay,
                openSpeed = motion.openSpeed,
                kind = kind,
                phase = phase,
                expansionScale = expansionScale * spread
            };

            Node last, previousTip;
            if (!latestNode.TryGetValue(chain, out last))
            {
                CommitNode(sample);
            }
            else if (liveTipOf.TryGetValue(chain, out previousTip))
            {
                Vector3d incoming = previousTip.rel - last.rel;
                Vector3d outgoing = sample.rel - previousTip.rel;
                float spacing = Mathf.Max(0.45f * radius, 0.8f);
                // Start the next segment at the corner, rather than placing its first
                // stored point beyond the corner and cutting across the bend.
                bool corner = incoming.sqrMagnitude > 0.01 && outgoing.sqrMagnitude > 0.0004 &&
                    Vector3d.Dot(incoming.normalized, outgoing.normalized) < 0.990268;
                // a nozzle that has turned by 3 degrees throws its smoke another way: the thrown track bends even where the track of the births is straight
                bool turned = sample.jetPush * sample.jet.MaxTravel > 5f && last.jetDir.sqrMagnitude > 0.5 && Vector3d.Dot(sample.jetDir, last.jetDir) < 0.99863;
                bool moved = incoming.sqrMagnitude >= spacing * spacing;
                bool propertyChange = sample.phase != last.phase || Mathf.Abs(sample.r0 - last.r0) >= last.r0 * 0.2f ||
                    Mathf.Abs(sample.dens - last.dens) >= 0.15f;
                // also by time: the last node of an engine that stands still would grow old and vanish under a burning engine, and its head with it
                bool refresh = previousTip.t - last.t >= (phase == TrailPhase.Group ? 0.4f : 0.25f * LifeOf(last));
                if (refresh || corner || moved || ((turned || propertyChange) && incoming.sqrMagnitude > 0.0004))
                    CommitNode(previousTip);
            }
            liveTipOf[chain] = sample;
        }

        private float nextBadPlaceLog;

        // after the last node that is not later in the order
        private void Insert(in Node item)
        {
            int lo = 0, hi = nodeCount;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                ref readonly Node m = ref nodes[mid];
                if (m.chain < item.chain || (m.chain == item.chain && m.t <= item.t)) lo = mid + 1; else hi = mid;
            }
            if (nodeCount == nodes.Length) System.Array.Resize(ref nodes, 2 * nodeCount);
            System.Array.Copy(nodes, lo, nodes, lo + 1, nodeCount - lo);
            nodes[lo] = item;
            nodeCount++;
        }

        // Once a frame: drops the smoke that is gone, chooses the nodes that are drawn, and works out their radius.
        private void AgeNodes(float now)
        {
            float lod = Mathf.Max(SmokeTuning.NewTrailLod, 0f);
            int kept = 0, drawn = -1, turn = Time.frameCount % 8;
            bool oldToo = Time.frameCount / 8 % 4 == 0;
            for (int i = 0; i < nodeCount; i++)
            {
                ref Node nd = ref nodes[i];
                float age = now - nd.t;
                if (age > LifeOf(nd)) continue;
                if (drawn >= 0 && nodes[drawn].chain != nd.chain) drawn = -1;
                bool last = i + 1 == nodeCount || nodes[i + 1].chain != nd.chain, look = nd.chain % 8 == turn && (oldToo || age < 10f);
                // the old end of the strand of a nozzle, where the common column has taken over: never drawn again (nine engines left ten times the nodes of one)
                if (!last && drawn < 0 && StrandOver(nd, now) && StrandOver(nodes[i + 1], now)) continue;
                bool needed = last || drawn < 0;
                if (look || needed || !nd.skip) { nd.was = nd.skip ? 0f : nd.radius; nd.radius = RadiusAt(nd, age); }
                // Which nodes the neighbours can do without: looked at every eighth frame, a chain at a time (it took most of the work of the trail); old smoke changes
                // slowly, it is looked at four times less often.
                if (needed) nd.skip = false;
                else if (look)
                {
                    nd.skip = false;
                    if (lod > 0f && age > 0.05f)
                    {
                        ref readonly Node before = ref nodes[drawn];
                        ref readonly Node next = ref nodes[i + 1];
                        if (CanSkipNode(before, nd, next, now, lod))
                        {
                            // Such a node goes for good, or the joints of the segments would flicker; but in a column not over a long way: the wind has layers
                            // and may yet bend the smoke there. Those are only skipped, in mature smoke.
                            if (nd.phase == TrailPhase.Nozzle || !FarEnough(before.rel, next.rel, Mathf.Max(60f, 0.5f * nd.radius))) continue;
                            nd.skip = age > 2f;
                        }
                    }
                }
                if (!nd.skip) drawn = kept;
                if (kept < i) nodes[kept] = nd;
                kept++;
            }
            nodeCount = kept;
        }
        private static bool StrandOver(in Node n, float now) { return n.phase == TrailPhase.Nozzle && now - n.t > n.window; }

        private void CommitNode(Node sample)
        {
            latestNode[sample.chain] = sample;
            Insert(sample);
            if (nodeCount > 2500) Thin();
        }

        private void CloseChain(int chain)
        {
            Node tip, last;
            if (liveTipOf.TryGetValue(chain, out tip) && latestNode.TryGetValue(chain, out last) &&
                (tip.rel - last.rel).sqrMagnitude > 0.0004)
                CommitNode(tip);
            Head h;
            if (heads.TryGetValue(chain, out h) && latestNode.TryGetValue(chain, out last)) Leave(h, last);
            heads.Remove(chain);
            lastPush.Remove(chain);
            latestNode.Remove(chain);
            liveTipOf.Remove(chain);
        }

        // The engine has stopped: what hangs between it and the trail is smoke like the rest. It stays where it is and widens and thins out with the trail; gone with
        // the engine, the thread vanished in one frame.
        private void Leave(Head h, Node tip)
        {
            float tipRadius = h.rTip * OpenWidth(h.openFrom), tipDensity = h.dens * OpenDensity(h.openFrom);
            if (h.n < 2 || tipDensity < 0.01f) return;
            float length, open = RootOpen(h, h.pts, tipRadius, out length), along = length;
            tip.openFrom = 1f; tip.openWay = 0f; tip.window = 0f; tip.enclose = 0f; tip.phase = TrailPhase.Independent; tip.t = Time.time;
            for (int k = h.n - 2; k >= 0; k--)
            {
                float piece = (float)(h.pts[k + 1] - h.pts[k]).magnitude;
                along -= piece;
                if (piece < 0.01f) continue;
                float o = Mathf.Clamp01(along / open);
                tip.rel = h.pts[k];
                tip.r0 = Mathf.Lerp(h.rRoot, tipRadius, Mathf.Pow(o, 0.8f));
                tip.dens = tipDensity * JetDensity(o, h.flame);
                CommitNode(tip);
            }
        }

        // The root runs from the nozzle to the emission point, about 100 m at speed: opened over all of it, the smoke showed only far behind the
        // flame, as a thin point. With a flame it opens within three of its own radii; the glow of the hot gas keeps the whole root.
        private static float RootOpen(Head h, Vector3d[] root, float tipRadius, out float length)
        {
            length = 0f;
            for (int k = 0; k + 1 < h.n; k++) length += (float)(root[k + 1] - root[k]).magnitude;
            return Mathf.Max(h.flame && h.openFrom >= 1f ? Mathf.Min(length, 3f * tipRadius) : length, 0.01f);
        }

        // too many nodes: along each chain a node is kept only where it is far enough from the one kept before it, as a share of the radius there,
        // and the share is doubled until few enough are left. By distance, not by number: dropping every second node again and again turned the
        // oldest smoke into single straight pieces of tens of seconds of flight, which jumped at every pass. The nodes that are not drawn go first:
        // nobody sees them go, and most of the time they are enough
        private readonly List<int> thinKeep = new List<int>(2501);
        private void Thin()
        {
            float now = Time.time;
            List<int> keep = thinKeep;
            for (int pass = 0; ; pass++)
            {
                bool unseenOnly = pass < 4;
                float share = 0.45f * (1 << (unseenOnly ? pass : pass - 4));
                keep.Clear();
                Vector3d last = Vector3d.zero;
                for (int i = 0; i < nodeCount; i++)
                {
                    ref readonly Node nd = ref nodes[i];
                    bool first = i == 0 || nodes[i - 1].chain != nd.chain, end = i + 1 == nodeCount || nodes[i + 1].chain != nd.chain;      // the first and the last node of a chain stay
                    if (first && end && now - nd.t > 1f && !latestNode.ContainsKey(nd.chain)) continue;          // a node that joins to nothing draws nothing (on a live chain it joins to the head)
                    if (!first && !end && (nd.skip || !unseenOnly) && !FarEnough(last, Thrown(nd), share * RadiusAt(nd, now - nd.t))) continue;
                    keep.Add(i); last = Thrown(nd);
                }
                if (keep.Count <= 1900 || pass > 9) break;
            }
            TrailDump.Event("thinned," + nodeCount + " nodes to " + keep.Count);
            for (int i = 0; i < keep.Count; i++) if (keep[i] != i) nodes[i] = nodes[keep[i]];
            nodeCount = keep.Count;
        }

        internal static bool FarEnough(Vector3d kept, Vector3d next, float spacing) { return (next - kept).sqrMagnitude >= (double)spacing * spacing; }

        // where the jet takes the smoke of a node: two nodes born on one spot lie far apart when the nozzle has turned between them
        private static Vector3d Thrown(in Node n) { return n.rel + n.jetDir * (double)(n.jetPush * n.jet.MaxTravel); }

        // a chain that carries on another one (the same smoke under a new key) starts at the old one's tip: starting at its own first push left a gap of speed * 0.02 s
        internal void Continue(int fromEmitter, int toEmitter)
        {
            int from; Node tip;
            if (!chainOf.TryGetValue(fromEmitter, out from) || !liveTipOf.TryGetValue(from, out tip)) return;
            tip.chain = nextChain++;
            chainOf[toEmitter] = tip.chain;
            EmissionStamp stamp;
            lastPush[tip.chain] = lastPush.TryGetValue(from, out stamp) ? stamp : new EmissionStamp(tip.t, 0f);
            CommitNode(tip);
        }

        // The smoke of an engine that has just been lit comes up over half a second: at once there was a thread a hundred metres long under the rocket.
        internal float Rise(int emitterId)
        {
            float born;
            return chainOf.ContainsKey(emitterId) && bornAt.TryGetValue(emitterId, out born) ? Mathf.SmoothStep(0f, 1f, (Time.time - born) / 0.5f) : 0f;
        }
        private readonly Dictionary<int, float> bornAt = new Dictionary<int, float>();

        // Smoke lies ON the sea, it never goes under it: a place (frame of the body) nearer to it than 'clear' metres is lifted, smoothly, so that the column bends onto the water.
        internal static Vector3d AboveSea(CelestialBody b, Vector3d rel, float clear)
        {
            if (!b.ocean) return rel;
            double from = rel.magnitude, height = from - b.Radius - clear, soft = 0.5 * clear;
            if (height > 4.0 * soft) return rel;
            double lifted = 0.5 * (height + System.Math.Sqrt(height * height + soft * soft));
            return rel * ((b.Radius + clear + lifted) / from);
        }

        public void EndChain(int emitterId, string why = "ended by the caller")
        {
            int chain;
            if (chainOf.TryGetValue(emitterId, out chain))
            {
                TrailDump.Event("end chain," + chain + ",emitter " + emitterId + "," + why);
                CloseChain(chain);
                chainOf.Remove(emitterId);
            }
        }

        // the head of the emitter's chain this frame (after Push): the points of the jet from the nozzle (pts[0]) to the emission point (pts[n - 1]), world space,
        // and the radius at the nozzle
        public void SetHead(int emitterId, List<Vector3> pts, float nozzleRadius, float radius, float density, float startRadius = -1f)
        {
            TrySetHead(emitterId, pts, nozzleRadius, radius, density, startRadius, false);
        }

        internal bool TrySetHead(int emitterId, List<Vector3> pts, float nozzleRadius, float radius, float density, float startRadius, bool flame, Transform nozzle = null, float openFrom = 1f)
        {
            int chain;
            if (body == null || pts == null || pts.Count < 1 || !chainOf.TryGetValue(emitterId, out chain)) return false;
            float headFade = AltitudeFade(body, pts[0]);
            if (headFade < 0.02f) { heads.Remove(chain); return false; }
            density *= headFade;
            QuaternionD inv = QuaternionD.Inverse(Rot(body));
            Head h;
            if (!heads.TryGetValue(chain, out h))
            {
                h = new Head();
                heads.Add(chain, h);
            }
            h.n = Mathf.Min(pts.Count, HeadPoints);
            for (int i = 0; i < h.n; i++) h.pts[i] = AboveSea(body, inv * ((Vector3d)pts[pts.Count - h.n + i] - body.position), 0.3f);
            h.nozzle = h.n > 2 && pts.Count == h.n && !(body.ocean && body.GetAltitude((Vector3d)pts[0]) < 1.0) ? nozzle : null;       // (under water it stays with the surface)
            if (h.nozzle != null) h.nozzleRotation = inv * (QuaternionD)h.nozzle.rotation;
            float spread, weatherDens, stay;
            WeatherAt(h.pts[h.n - 1], out spread, out weatherDens, out stay);
            density *= weatherDens;
            // the shader draws a capsule 1.6x wider than its radius: at the full nozzle radius the root swelled out over the bell of the engine (the smoke "through the engine")
            h.rRoot = Mathf.Max(nozzleRadius * SmokeTuning.NewTrailRootWidth, 0.3f); h.rTip = startRadius > 0f ? startRadius : StartRadius(radius); h.dens = density; h.flame = flame; h.openFrom = openFrom;
            return true;
        }
        // THE SMOKE STILL GLOWS WHERE IT LEAVES THE FLAME: the grains and the soot in it cool on the way, so the flame has no end where grey smoke begins at once. Hot over
        // the length of the flame that burns there (Waterfall or particles, as measured), cold a little way behind it. By the place and not by the chain: the trails of
        // nozzles side by side join a chain of their own.
        private struct Fire { public Transform nozzle; public Vector3 at; public float length, strength, time, now; }
        private readonly Dictionary<int, Fire> fires = new Dictionary<int, Fire>();
        private readonly List<Fire> burning = new List<Fire>();
        private readonly List<int> fireKeys = new List<int>();

        internal void Burn(int nozzleKey, Transform nozzle, float flameLength, float strength)
        {
            if (nozzle == null || flameLength < 0.5f) return;
            fires[nozzleKey] = new Fire { nozzle = nozzle, length = flameLength, strength = strength, time = Time.time };
        }

        private void PlaceFlames(float now)
        {
            burning.Clear(); fireKeys.Clear();
            if (fires.Count == 0) return;
            fireKeys.AddRange(fires.Keys);
            QuaternionD toBody = QuaternionD.Inverse(Rot(body));
            foreach (int key in fireKeys)
            {
                Fire f = fires[key];
                f.now = f.strength * Mathf.Clamp01(1.25f - (now - f.time) / 0.4f);      // an engine that stops: its smoke cools in half a second
                if (f.nozzle == null || f.now <= 0f || now < f.time) { fires.Remove(key); continue; }
                f.at = (Vector3)(toBody * ((Vector3d)f.nozzle.position - body.position) - anchor);
                burning.Add(f);
            }
        }

        private float HeatAt(Vector3 point, float age, PlumeKind kind)
        {
            if (burning.Count == 0 || age > 2f) return 0f;
            // what glows are the oxide grains of a solid motor and the soot of a sooty flame; steam does not
            float glows = kind == PlumeKind.Solid ? 1f : kind == PlumeKind.Kerolox ? 0.85f : kind == PlumeKind.Methalox ? 0.5f : 0f;
            if (glows <= 0f) return 0f;
            float heat = 0f;
            for (int i = 0; i < burning.Count; i++)
            {
                float way = (point - burning[i].at).magnitude / burning[i].length;
                heat = Mathf.Max(heat, burning[i].now * (1f - Mathf.Clamp01((way - 0.4f) / 2.6f)));
            }
            return heat * glows * (1f - Mathf.SmoothStep(0f, 1f, (age - 0.8f) / 1.2f));       // on the pad the smoke stays near the nozzle: there it cools by time
        }


        // The rendered lip and first tangent follow the current nozzle pose. The
        // correction dies along the root so its emission point stays in the wake.
        internal static void FitHeadToNozzle(Vector3d[] sampled, Vector3d[] output, int count,
            Vector3d liveNozzle, QuaternionD rotationDelta)
        {
            Vector3d oldNozzle = sampled[0];
            for (int i = 0; i < count - 1; i++)
            {
                double f = i <= 1 ? 0.0 : (double)(i - 1) / (count - 2);
                double weight = 1.0 - f * f * (3.0 - 2.0 * f);
                Vector3d attached = liveNozzle + rotationDelta * (sampled[i] - oldNozzle);
                output[i] = sampled[i] + (attached - sampled[i]) * weight;
            }
            output[count - 1] = sampled[count - 1];
        }

        // the density of the root along the jet (0 = nozzle, 1 = fully open): with a flame there it starts from nothing (the flame shows, and the bell of the engine is not covered)
        private static float JetDensity(float f, bool flame) { return flame ? Mathf.SmoothStep(0f, 1f, f) : Mathf.Lerp(0.3f, 1f, Mathf.SmoothStep(0f, 1f, f)); }

        internal const float JetRadius = 45f;      // m: how wide the jet's own mixing makes the smoke
        public static float StartRadius(float radius) { return Mathf.Max(radius * 3.5f, 5f); }

        // KSP's events read the type of the handler's target: Add throws for a static method, so the handler belongs to an object
        private sealed class SceneHook { public void Changed(GameScenes scene) { if (instance != null) instance.Clear(); } }
        private static readonly SceneHook sceneHook = new SceneHook();
        public static void HookSceneChange() { GameEvents.onGameSceneLoadRequested.Add(sceneHook.Changed); }

        // the DLL is being reloaded: the event, the proxy object (its driver releases the renderer when destroyed) and the trail itself go
        internal static void Shutdown()
        {
            GameEvents.onGameSceneLoadRequested.Remove(sceneHook.Changed);
            if (instance == null) return;
            if (instance.go != null) Object.DestroyImmediate(instance.go);
            instance = null;
        }

        public void Clear()
        {
            nodeCount = 0; latestNode.Clear(); liveTipOf.Clear(); chainOf.Clear(); heads.Clear(); lastPush.Clear(); bornAt.Clear(); haveAnchor = false;
            if (mr != null) { mr.enabled = false; SmokeRenderRegistry.SetActive(mr, false); }
        }

        // THE SMOKE GROWS OUT OF THE FLAME: born inside it at its full width and density it was a ball far wider than the fire, with a hard edge across it. It opens over
        // the length of the flame and a little beyond (OpenLength, and for a short flame far enough to widen gently: OpenRadii). openFrom = the share of that way at which it is born, 1 = open.
        internal const float OpenLength = 1.25f, OpenRadii = 3f;       // x length of the flame; past its end, x radius of the open smoke
        internal static float OpenWidth(float share) { return Mathf.Lerp(0.42f, 1f, Mathf.SmoothStep(0f, 1f, share)); }
        internal static float OpenDensity(float share) { return Mathf.Lerp(0.1f, 1f, Mathf.SmoothStep(0f, 1f, share)); }

        // airSpeed = how fast the rocket leaves the smoke behind; within > 0: open by that age at the latest (there a common column takes over)
        internal static void OpenAlongFlame(ref TrailMotion motion, float standoff, float flameLength, float radius, float airSpeed, float within)
        {
            float way = flameLength > 0.4f ? Mathf.Max(OpenLength * flameLength, flameLength + OpenRadii * radius) : 0f;
            motion.openFrom = 1f; motion.openWay = 0f; motion.openSpeed = airSpeed;
            if (way <= 0.5f || standoff >= way) return;
            motion.openFrom = standoff / way;
            motion.openWay = way - standoff;
            if (within > 0f) motion.openWay = Mathf.Clamp(airSpeed * within + motion.jet.Travel(within) * motion.push, 0.01f, motion.openWay);
        }

        private static float OpenAt(in Node node, float age)
        {
            if (node.openWay <= 0f) return 1f;
            return node.openFrom + (1f - node.openFrom) * (node.openSpeed * age + node.jet.Travel(age) * node.jetPush) / node.openWay;
        }

        // a stretch of smoke from the older end a to the newer end b
        private void AddStretch(in EvaluatedNode a, in EvaluatedNode b, float firm)
        {
            geometry.Add(a.position, a.radius * OpenWidth(a.open), b.position, b.radius * OpenWidth(b.open),
                new Vector4(a.fade, b.fade, 1f, firm),      // the density stands at the two ends: with one for the whole segment it jumped when a node went
                new Vector4(a.heat, b.heat, a.dens * OpenDensity(a.open), b.dens * OpenDensity(b.open)), new Vector4(a.soot, b.soot, 0f, 0f), a.motion, b.motion);
        }

        private static float RadiusAt(in Node node, float age)
        {
            float r0 = node.r0;
            float spread = SmokeTuning.TrailSpread(node.kind) * node.expansionScale;
            float rEnd = Mathf.Max(Mathf.Min(JetRadius, SmokeTuning.NewTrailMaxRadius) * spread, r0);
            float wide = SmokeTuning.NewTrailMaxRadius * spread;
            // Once the long widening reaches its cap, the jet radius cannot affect it.
            if (age >= 121f && wide >= rEnd + Mathf.Max(0.001f, rEnd * 1e-6f))
                return Mathf.Max(wide, node.enclose);
            float growthTime = Mathf.Max(SmokeTuning.NewTrailGrowTau, 0.5f);
            // Fresh exhaust stays narrow next to the nozzle. Entrainment ramps in
            // continuously before reverting to the normal saturating expansion.
            float mixTime = Mathf.Min(0.85f, growthTime * 0.18f);
            float mixingAge = age * (age / (age + mixTime));
            float radius = r0 + (rEnd - r0) * (1f - Mathf.Exp(-mixingAge / growthTime));
            // never thinner than the jet that carries it: where it has been thrown far, it has grown wide (1 m of width for 5 m of the way)
            if (node.jetPush > 0f) radius = Mathf.Max(radius, Mathf.Min(r0 + node.jet.Growth(age) * node.jetPush, rEnd));
            return Mathf.Max(Widen(radius, wide, age), node.enclose);
        }

        // THE LONG WIDENING (the idea of KSA's trail): the jet's own mixing is over in seconds, after it the air keeps spreading the column for two minutes.
        internal static float Widen(float jet, float wide, float age)
        {
            float spread = wide * Mathf.Max(age, 0f) / 120f;
            return Mathf.Min(Mathf.Sqrt(jet * jet + spread * spread), Mathf.Max(wide, jet));
        }

        // smooth 1-D value noise in [0, 1]
        private static float Hash1(int i, int seed) { unchecked { int h = i * 374761393 + seed * 668265263; h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffff) / 65535f; } }
        private static float Smooth1D(float x, int seed)
        {
            int i = Mathf.FloorToInt(x); float f = x - i; f = f * f * (3f - 2f * f);
            return Mathf.Lerp(Hash1(i, seed), Hash1(i + 1, seed), f);
        }
        private static float WidthK(float tEmit)
        {
            float w = SmokeTuning.NewTrailWobble;
            if (w <= 0f) return 1f;
            return 1f + 0.15f * w * (Smooth1D(tEmit * 0.10f, 11) * 2f - 1f);
        }
        private static Vector3 Wander(float tEmit, float age, float radius)
        {
            float w = SmokeTuning.NewTrailWobble;
            if (w <= 0f) return Vector3.zero;
            // the wander grows with the age (a young node is where the nozzle is), up to about half of the radius. It is ALIVE: the noise moves on with the age of the
            // node (slowly: neighbours, born at nearly the same moment, move together), so the column keeps swirling instead of hanging frozen where it was laid
            float grow = Mathf.Clamp01(age / 8f);
            float ph = tEmit * 0.09f + age * 0.06f * SmokeTuning.NewTrailLively;
            Vector3 d = new Vector3(Smooth1D(ph, 21) - 0.5f, Smooth1D(ph, 22) - 0.5f, Smooth1D(ph, 23) - 0.5f) * 2f;
            return d * (0.22f * w * radius * grow * SmokeTuning.NewTrailLively);
        }

        // WIND IN LAYERS (the idea of the wind drift of KSA): horizontal, its direction and strength change with the altitude, so a climbing trail is sheared into
        // zig-zags as it ages. A function of the birth place only; the result is in units of the wind speed setting.
        private const double WindLayer = 450.0;
        private static Vector3 WindAt(Vector3d rel)
        {
            Vector3d up = rel.normalized;
            float x = (float)(rel.magnitude / WindLayer);
            Vector3d v = new Vector3d(Smooth1D(x, 31) - 0.5f, Smooth1D(x, 32) - 0.5f, Smooth1D(x, 33) - 0.5f) * 2.0;
            return (Vector3)(v - up * Vector3d.Dot(v, up));
        }

        // how far a wind of the set speed has blown by this age: nothing for the first 5 s (the fresh exhaust has its own motion), then it eases into the full speed
        private static float WindRun(float age)
        {
            float t = Mathf.Max(age - 5f, 0f);
            return SmokeTuning.NewTrailWind * t * t / (t + 10f);
        }
        private static Vector3 WindOffset(in Node n, float age) { return n.wind * WindRun(age); }

        // THE WIND TAKES THE TRAIL APART (the idea of KSA: smoke dissolves as it drifts, measured against its own width). loose = the run of the wind in widths of the
        // smoke, faster where the layer is stronger and more turbulent; every stretch comes apart with age, even in a calm layer. From it: x radius,
        // x density, firmness of the edge, x fade. Spread wide and see-through, hardly eroded: eating it with the noise cut it into tufts. loose 0 changes nothing.
        private static Vector4 Disperse(float loose)
        {
            float wide = 1f + 1.5f * loose / (1f + 0.4f * loose);
            return new Vector4(wide, 1f / (wide * wide), 1f / (1f + 0.9f * loose), 1f - 0.06f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 4f, loose)));
        }

        // THE THROWN SMOKE: the jet of its nozzle carries it on and slows as it takes in air (see TrailJet: the same law widens it), then its heat lifts it slowly.
        // Added to the position of a node, in the frame of the body.
        private static Vector3 Drift(in Node n, float age)
        {
            Vector3 d = WindOffset(n, age);
            if (n.jetPush > 0f)
            {
                d += (Vector3)n.jetDir * (n.jet.Travel(age) * n.jetPush);
            }
            float rise = SmokeTuning.NewTrailRise;
            if (rise > 0f)
            {
                Vector3d up = n.rel.normalized;
                d += (Vector3)up * (rise * age / (1f + age / 40f));
            }
            return d;
        }

        private static float LifeOf(in Node node) { return Mathf.Max(SmokeTuning.NewTrailLife * SmokeTuning.TrailPersistence(node.kind) * node.stay, 3f); }

        // WEATHER LAYERS. wet 0..1 of the layer, temperature of the air (K): moist air spreads the smoke into a thicker column that stays, dry air
        // takes it away; moist AND cold freezes into ice crystals, which stay the longest (a contrail). The factors are a visual choice.
        public static void Weather(float wet, float temperature, float amount, out float spread, out float dens, out float stay)
        {
            float ice = Mathf.Clamp01((250f - temperature) / 30f) * wet;
            spread = Mathf.Lerp(1f, Mathf.Lerp(0.75f, 1.15f, wet) + 0.15f * ice, amount);
            dens = Mathf.Lerp(1f, Mathf.Lerp(0.7f, 1.15f, wet) + 0.2f * ice, amount);
            stay = Mathf.Lerp(1f, Mathf.Lerp(0.6f, 1.2f, wet) + 1.3f * ice, amount);
        }

        // KSP has no weather: layers about 2 km thick, drawn anew for every day, over worlds with oceans. Nothing changes below 500 m (the pad),
        // and the layers end above the tropopause (the stratosphere is dry and even): fading between 10 and 4 kPa, on the Earth about 16 to 22 km.
        private void WeatherAt(Vector3d rel, out float spread, out float dens, out float stay)
        {
            spread = dens = stay = 1f;
            if (!body.atmosphere || !body.ocean) return;
            double altitude = rel.magnitude - body.Radius;
            float amount = Mathf.Clamp01(SmokeTuning.NewTrailWeather) * Mathf.InverseLerp(500f, 2000f, (float)altitude)
                         * Mathf.InverseLerp(4f, 10f, (float)body.GetPressure(altitude));
            if (amount <= 0f) return;
            double day = System.Math.Floor(Planetarium.GetUniversalTime() / System.Math.Max(body.solarDayLength, 1.0));
            float wet = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.7f, Smooth1D((float)(altitude / 2000.0 + (day % 1000.0) * 7.31), 73)));
            Weather(wet, (float)body.GetTemperature(altitude), amount, out spread, out dens, out stay);
        }

        // the soot of a kind's smoke at an age: full where it leaves the engine, diluted by the air as it ages.
        private static float SootAt(in Node node, float age)
        {
            return SmokeTuning.TrailSoot(node.kind) * Mathf.Exp(-age / Mathf.Max(SmokeTuning.TrailSootTime, 1f));
        }

        private static float FadeAt(in Node node, float age)
        {
            float life = LifeOf(node);
            // linear from birth: the erosion takes the old, wide smoke apart into billows long before it is gone (held at full to the end it stayed a solid pipe)
            float fade = 1f - Mathf.Clamp01(age / life);
            // no fade-in of the young smoke: the fade shrinks the SHAPE, so the noise ate the young part and cut the trail below the flame. The smoke grows out of
            // the flame through the density of the root (JetDensity) instead
            return fade;          // strands and column are never faded into each other: their segments are CUT at an age (see TrailJet.AgeWindow)
        }

        private void Ensure()
        {
            if (go != null) return;
            go = new GameObject("PlumeTrails.CapsuleTrail");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<MeshFilter>().sharedMesh = VolumeProxyMesh.Cube;
            mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mat = new Material(TrailShader) { renderQueue = 3004 };
            activeTrailKeyword = null;
            mr.sharedMaterial = mat;
            mr.enabled = false;
            SmokeRenderRegistry.Register(mr, mb);
            go.AddComponent<CapsuleTrailDriver>();
        }

        private EvaluatedNode EvaluateNode(int index, float now, bool useMotion)
        {
            EvaluatedNode value = evaluatedNodes[index];
            if (value.valid) return value;

            ref readonly Node node = ref nodes[index];
            float age = now - node.t;
            float radius = node.radius;
            value.valid = true;
            Vector3 drift = Drift(node, age) + Wander(node.t, age, radius);
            value.open = OpenAt(node, age);
            value.position = (Vector3)(AboveSea(body, node.rel + (Vector3d)drift, Mathf.Min(0.35f * radius * OpenWidth(value.open), 10f)) - anchor);       // a dome on the water: the shader cuts off what is under it
            Vector4 apart = Disperse(Mathf.Max(WindRun(age) * (0.45f + node.wind.magnitude) * node.shear / Mathf.Max(2.2f * radius, 1f) - 0.2f, 0f));      // - 0.2: the fresh column stays as it is
            value.radius = radius * WidthK(node.t) * apart.x;
            value.dens = node.dens * apart.y;
            value.firm = apart.z;
            value.fade = FadeAt(node, age) * apart.w;
            value.soot = SootAt(node, age);
            value.heat = HeatAt(value.position, age, node.kind);
            value.motion = PackMotion(useMotion && node.was > 0f ? node.was / Mathf.Max(radius, 0.01f) : 1f);
            evaluatedNodes[index] = value;
            return value;
        }

        // the point a share u of the way along a segment, for a segment cut at an age
        private static EvaluatedNode Between(EvaluatedNode a, EvaluatedNode b, float u)
        {
            EvaluatedNode n;
            n.valid = true;
            n.position = Vector3.Lerp(a.position, b.position, u);
            n.radius = Mathf.Lerp(a.radius, b.radius, u);
            n.fade = Mathf.Lerp(a.fade, b.fade, u);
            n.dens = Mathf.Lerp(a.dens, b.dens, u);
            n.firm = Mathf.Lerp(a.firm, b.firm, u);
            n.soot = Mathf.Lerp(a.soot, b.soot, u);
            n.heat = Mathf.Lerp(a.heat, b.heat, u);
            n.open = Mathf.Lerp(a.open, b.open, u);
            n.motion = Vector4.Lerp(a.motion, b.motion, u);
            return n;
        }

        // WHAT THE TEMPORAL UPSCALING IS TOLD ABOUT THE MOTION OF THE SMOKE: only that it widens - never that it travels. What the eye sees inside the smoke is the noise,
        // and the noise stands still in the world while the smoke is thrown through it (and the root moves along with the rocket). Told to follow the travel, the history
        // was dragged along while the pattern stayed: balls crawling down the strands and repeated, dashed copies behind the flame. The trail of KSA reports the same:
        // its segments are given a stationary previous position and only their previous radius.
        private static Vector4 PackMotion(float radiusRatio)
        {
            return new Vector4(0f, 0f, 0f, radiusRatio);
        }

        internal void ReleaseRenderer()
        {
            SmokeRenderRegistry.Remove(mr);
            geometry.Dispose();
            if (mat != null) Object.Destroy(mat);
            mat = null;
            mr = null;
            go = null;
        }

        // the mod is off: the proxy is not drawn (the nodes stay: switched on again, the trail is still there)
        // The distance from the eye to the smoke itself. The box of a pitched-over trail is mostly empty: it lowered the resolution kilometres from any smoke.
        internal bool TryDistance(Renderer r, Vector3 eye, float maxDistance, out float distance)
        {
            distance = 0f;
            if (mr == null || r != mr) return false;
            Transform t = mr.transform;
            Vector3 trailEye = Quaternion.Inverse(t.rotation) * (eye - t.position) + (geometry.Min + geometry.Max) * 0.5f;
            distance = geometry.Distance(trailEye, maxDistance);
            return true;
        }

        // the share of the screen of this camera that the smoke hides
        private readonly ScreenCover cover = new ScreenCover();
        internal float Cover(Camera cam)
        {
            cover.Clear();
            if (mr == null || !go.activeInHierarchy) return 0f;
            Transform t = mr.transform, c = cam.transform; Quaternion back = Quaternion.Inverse(t.rotation);
            float tanY = Mathf.Tan(0.5f * Mathf.Deg2Rad * cam.fieldOfView);
            geometry.Cover(cover, back * (c.position - t.position) + (geometry.Min + geometry.Max) * 0.5f, back * c.right, back * c.up, back * c.forward, tanY * cam.aspect, tanY);
            return cover.Share;
        }

        public void HideWhenOff() { if (mr != null) { mr.enabled = false; SmokeRenderRegistry.SetActive(mr, false); } }

        private static bool CanSkipNode(in Node a, in Node b, in Node c, float now, float lod)
        {
            if (a.phase != b.phase || b.phase != c.phase) return false;

            // Simplify only nearly straight stretches, and never because the camera moved. Neighbours that lie close to each other in the wide smoke may be a little less even.
            float radius = b.radius, along;
            Vector3d endA = Thrown(a), endC = Thrown(c);
            bool dense = !FarEnough(endA, endC, 0.5f * radius);
            if (!dense && !(c.t - a.t < 0.6f && (endA - a.rel - endC + c.rel).sqrMagnitude < 4.0)) return false;
            float tolerance = dense ? 0.05f * radius : Mathf.Min(radius * 0.06f * lod, 4f);

            // The node itself has to lie between them, where the jet takes the smoke as well as where it is now (with the wind): at the turning point of smoke
            // thrown down and back up again both neighbours are near each other and it is not. Without it the trail there was gone within one frame.
            if (!OnWay(Thrown(b) - endA, endC - endA, tolerance, out along)) return false;
            Vector3 driftA = Drift(a, now - a.t);
            if (!OnWay(b.rel - a.rel + (Vector3d)(Drift(b, now - b.t) - driftA), c.rel - a.rel + (Vector3d)(Drift(c, now - c.t) - driftA), tolerance, out along)) return false;
            return Mathf.Abs(radius - Mathf.Lerp(a.radius, c.radius, along)) < tolerance && Mathf.Abs(b.dens - Mathf.Lerp(a.dens, c.dens, along)) < 0.1f;
        }

        // whether the point b lies on the way from the origin to c; along = how far on it
        internal static bool OnWay(Vector3d b, Vector3d c, float tolerance, out float along)
        {
            double lengthSquared = c.sqrMagnitude;
            along = lengthSquared > 1e-8 ? (float)System.Math.Max(0.0, System.Math.Min(1.0, Vector3d.Dot(b, c) / lengthSquared)) : 0f;
            return (b - c * (double)along).sqrMagnitude < (double)tolerance * tolerance;
        }

        // every frame: the age laws, the capsules, the bounding spheres, the buffers, the proxy cube
        public void Tick()
        {
            if (!SmokeTuning.NewTrail || !ModSettings.Enabled || TrailShader == null || !SystemInfo.supportsComputeShaders || body == null || nodeCount < 1)
            {
                if (mr != null) { mr.enabled = false; SmokeRenderRegistry.SetActive(mr, false); }
                return;
            }
            float now = Time.time;
            float step = TimeWarp.fixedDeltaTime;
            deadEmitters.Clear();
            foreach (KeyValuePair<int, int> emitter in chainOf)
            {
                EmissionStamp pushed;
                if (lastPush.TryGetValue(emitter.Value, out pushed) && pushed.Expired(now, step, 0.3f))
                    deadEmitters.Add(emitter.Key);
            }
            foreach (int emitter in deadEmitters) EndChain(emitter, "emission timed out");

            // Different fuels dissipate at different ages; expired nodes need not be a list prefix.
            AgeNodes(now);
            if (nodeCount < 1) { if (mr != null) { mr.enabled = false; SmokeRenderRegistry.SetActive(mr, false); } return; }
            Ensure();

            int n = nodeCount;
            if (evaluatedNodes.Length < n) evaluatedNodes = new EvaluatedNode[Mathf.NextPowerOfTwo(n)];
            System.Array.Clear(evaluatedNodes, 0, n);
            float dt = Mathf.Max(Time.deltaTime, 0f);
            // (every preset: Ultra and High go below full resolution when the smoke is close, and the temporal upscale then needs the motion of the smoke)
            bool useMotion = SmokeTuning.TemporalUpscale && !SmokeTuning.TrailCostDebug && SystemInfo.supportedRenderTargetCount >= 2;
            int frame = Time.frameCount;
            PlaceFlames(now);
            geometry.Begin();
            TrailDump.BeginFrame();
            Dictionary<int, int> prevOfChain = prevScratch;
            prevOfChain.Clear();
            for (int i = 0; i < n && geometry.Count < MaxSegments; i++)
            {
                ref readonly Node b = ref nodes[i];
                int pi;
                if (b.skip) continue;
                if (prevOfChain.TryGetValue(b.chain, out pi))
                {
                    // THE SEGMENT belongs to the phase of its newer node (the one it was laid for): a nozzle that joins a group keeps what it threw out before
                    ref readonly Node older = ref nodes[pi];
                    float u0 = 0f, u1 = 1f;
                    if (b.phase != TrailPhase.Independent && !TrailJet.AgeWindow(now - older.t, now - b.t,
                            older.phase == b.phase ? older.window : b.window, b.window, b.phase == TrailPhase.Group, out u0, out u1))
                    {
                        prevOfChain[b.chain] = i;
                        continue;
                    }
                    EvaluatedNode a = EvaluateNode(pi, now, useMotion);
                    EvaluatedNode end = EvaluateNode(i, now, useMotion);
                    if (u0 > 0f || u1 < 1f)
                    {
                        EvaluatedNode from = a, to = end;
                        a = Between(from, to, u0);
                        end = Between(from, to, u1);
                    }
                    if (TrailDump.Collecting)
                        TrailDump.Segment("body", b.chain, b.phase.ToString(), now - older.t, now - b.t, a.position, a.radius, end.position, end.radius, a.fade, end.fade, 0.5f * (a.dens + end.dens));
                    if (a.fade > 0f || end.fade > 0f)
                        AddStretch(a, end, 0.5f * (a.firm + end.firm));
                }
                prevOfChain[b.chain] = i;
            }
            // the live heads: the link from the newest node of the chain to the emission point, and the root from inside the flame
            QuaternionD rot = Rot(body);
            QuaternionD toBody = QuaternionD.Inverse(rot);
            Vector3d bodyPosition = body.position;
            foreach (KeyValuePair<int, Head> kv in heads)
            {
                Head h = kv.Value;
                int li;
                if (!prevOfChain.TryGetValue(kv.Key, out li)) continue;
                if (h.n < 1 || geometry.Count + h.n > MaxSegments) continue;
                EvaluatedNode last = EvaluateNode(li, now, useMotion);
                ref readonly Node newest = ref nodes[li];
                Vector3 tip = (Vector3)(h.pts[h.n - 1] - anchor);
                float tipRadius = h.rTip * WidthK(now) * OpenWidth(h.openFrom), tipDensity = h.dens * OpenDensity(h.openFrom);
                if (TrailDump.Collecting)
                    TrailDump.Segment("link", kv.Key, newest.phase.ToString(), now - newest.t, 0f, last.position, last.radius, tip, tipRadius, last.fade, 1f, 0.5f * (last.dens + tipDensity));
                Vector4 tipMotion = h.MotionAt(tipRadius, h.renderedTipRadius, frame);
                // A zero-length capsule shows the first emission as a sphere.
                AddStretch(last, new EvaluatedNode { valid = true, position = tip, radius = h.rTip * WidthK(now), fade = 1f, dens = h.dens, firm = 1f, soot = SootAt(newest, 0f), heat = HeatAt(tip, 0f, newest.kind),
                    open = h.openFrom, motion = tipMotion }, 0.5f * (last.firm + Mathf.Max(last.firm, 1f)));
                Vector3d[] root = h.pts;
                if (h.nozzle != null)
                {
                    Vector3d liveNozzle = toBody * ((Vector3d)h.nozzle.position - bodyPosition);
                    QuaternionD liveRotation = toBody * (QuaternionD)h.nozzle.rotation;
                    FitHeadToNozzle(h.pts, renderedHead, h.n, liveNozzle, liveRotation * QuaternionD.Inverse(h.nozzleRotation));
                    root = renderedHead;
                }
                float rootLength, open = RootOpen(h, root, tipRadius, out rootLength);
                float along = 0f, soot = SootAt(newest, 0f);
                for (int k = 0; k + 1 < h.n; k++)
                {
                    float f0 = k / (float)(h.n - 1), f1 = (k + 1) / (float)(h.n - 1);
                    float o0 = Mathf.Clamp01(along / open);
                    along += (float)(root[k + 1] - root[k]).magnitude;
                    float o1 = Mathf.Clamp01(along / open);
                    Vector3 p0 = (Vector3)(root[k] - anchor), p1 = (Vector3)(root[k + 1] - anchor);
                    if ((p1 - p0).sqrMagnitude < 0.0001f) continue;
                    float taper0 = Mathf.Pow(o0, 0.8f), taper1 = Mathf.Pow(o1, 0.8f);
                    float r0s = Mathf.Lerp(h.rRoot, tipRadius, taper0), r1s = Mathf.Lerp(h.rRoot, tipRadius, taper1);
                    float oldRadius0 = Mathf.Lerp(h.renderedRootRadius, h.renderedTipRadius, taper0);
                    float oldRadius1 = Mathf.Lerp(h.renderedRootRadius, h.renderedTipRadius, taper1);
                    if (TrailDump.Collecting)
                        TrailDump.Segment("root", kv.Key, "Head", 0f, 0f, p0, r0s, p1, r1s, JetDensity(o0, h.flame), JetDensity(o1, h.flame), tipDensity);
                    geometry.Add(p0, r0s, p1, r1s, new Vector4(1f, 1f, tipDensity, 1f),
                        new Vector4(HeatAt(p0, 0f, newest.kind), HeatAt(p1, 0f, newest.kind), JetDensity(o0, h.flame), JetDensity(o1, h.flame)), new Vector4(soot * f0, soot * f1, 0f, 0f),      // no soot at the nozzle (the hot gas glows), all of it where the smoke begins: at once it was a hard edge across the trail
                        h.RootMotionAt(r0s, oldRadius0, frame, root, k), h.RootMotionAt(r1s, oldRadius1, frame, root, k + 1));
                }
                if (useMotion) h.Remember(frame, tipRadius, root);
            }
            int ns = geometry.Count;
            if (TrailDump.Collecting)
            {
                for (int i = 0; i < n; i++)
                {
                    ref readonly Node nd = ref nodes[i];
                    TrailDump.Node(nd.chain, nd.phase.ToString(), now - nd.t, nd.window, nd.r0, nd.jetPush, (Vector3)(nd.rel - anchor));
                }
                Camera view = Camera.main;
                if (view != null)
                {
                    TrailDump.EndFrame((Vector3)(toBody * ((Vector3d)view.transform.position - bodyPosition) - anchor),
                        (Vector3)(toBody * (Vector3d)view.transform.forward), (Vector3)(toBody * (Vector3d)view.transform.up), view.fieldOfView, ns, n);
                }
            }
            if (ns == 0) { HideWhenOff(); return; }

            geometry.Upload(mb, useMotion);
            Vector3 mn = geometry.Min, mx = geometry.Max;
            // the frame in the world: the anchor (double precision, then a float: the world is the floating one, small numbers) and the rotation of the body
            Vector3 anchorW = (Vector3)(bodyPosition + rot * anchor);
            Quaternion q = body.bodyTransform.rotation;
            Matrix4x4 w2l = Matrix4x4.Rotate(Quaternion.Inverse(q));
            Vector3 ctrL = (mn + mx) * 0.5f;
            Vector3 ctrW = anchorW + q * ctrL;

            go.SetActive(true);
            mr.enabled = false;       // drawn explicitly by the reduced-resolution renderer (a second, direct draw would double it)
            go.transform.position = ctrW;
            go.transform.rotation = q;
            // Bounds already include the inflated capsule rim. A diagonal-sized cube
            // shaded a large empty square around every long, narrow trail.
            go.transform.localScale = mx - mn + Vector3.one * 4f;

            if (now >= lookStamp)
            {
                lookStamp = now + 0.5f;
                SmokeTuning.Apply(lookBlock);
                Color sunBase = lookBlock.GetColor("_SunlitColor");
                ScattererSun.ApplyAt(lookBlock, ctrW);
                lookSky = lookBlock.GetColor("_AmbientSkyColor"); lookGnd = lookBlock.GetColor("_AmbientGroundColor");
                lookShadow = lookBlock.GetColor("_ShadowColor"); lookSun = lookBlock.GetColor("_SunlitColor");
                // the tint of the light (Scatterer's sun at a low sun, the sky and the ground) is kept only in part: under a cloud deck the smoke is nearly neutral, and the full
                // tint made the whole plume yellow. The luminance stays (only the hue is pulled toward grey).
                lookSunRaw = lookSun;
                // TWILIGHT BY HEIGHT: the colour of the sun at 8 heights over the trail. With a high sun every entry is the one colour of the trail (the day look is
                // unchanged); as the sun gets low the entries take their own colour: red low down, pale high up.
                Vector4 sv = Shader.GetGlobalVector("_SmokeSunDir");
                Vector3 toSun = new Vector3(sv.x, sv.y, sv.z).normalized;
                Vector3 upW = (ctrW - (Vector3)body.position).normalized;
                float low = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.35f, Vector3.Dot(upW, toSun)));
                float duskTop = Mathf.Max((float)body.atmosphereDepth * 0.6f, 1000f);
                for (int i = 0; i < sunByHeight.Length; i++)
                {
                    float share = i / (float)(sunByHeight.Length - 1);
                    Color tint = ScattererSun.TintAt((Vector3)body.position + upW * ((float)body.Radius + duskTop * share * share));
                    sunByHeight[i] = Color.Lerp(lookSunRaw, sunBase * tint, low);
                }
                dusk = new Vector4(toSun.sqrMagnitude > 0.5f ? 1f : 0f, 1f / duskTop, 0f, 0f);
                float k = Mathf.Clamp01(SmokeTuning.NewTrailTint);
                lookSun = Neutral(lookSun, k); lookShadow = Neutral(lookShadow, k); lookSky = Neutral(lookSky, k); lookGnd = Neutral(lookGnd, k);
            }
            mb.SetVector("_TrAnchorW", anchorW);
            mb.SetMatrix("_TrW2L", w2l);
            // Compress high legacy density values so the trail remains translucent.
            // Use the same extinction gain for sight, self-shadowing and ground shadow.
            float densitySetting = Mathf.Max(SmokeTuning.NewTrailDensityK, 0f);
            float extinctionGain = SmokeTuning.NewTrailSoftDensity ? 0.6f * densitySetting / (1f + densitySetting / 8f) : densitySetting;      // classic: the control IS the extinction (as in the first 1.1.0 build)
            mb.SetVector("_TrLook", new Vector4(extinctionGain, SmokeTuning.NewTrailErosion, SmokeTuning.NewTrailSharpness, SmokeTuning.NewTrailNoiseFreq));
            mb.SetFloat("_TrShadowOn", SmokeTuning.NewTrailShadow ? 1f : 0f);
            SmokeQuality.Profile quality = SmokeQuality.Current;
            mb.SetFloat("_TrSootDark", SmokeTuning.TrailSootDarkness);
            mb.SetVector("_TrQuality", new Vector4(Mathf.Round(500f * quality.marchScale), quality.lightNear, quality.lightFull, quality.marchScale < 0.8f ? 4f : 2f));
            mb.SetFloat("_TrLod", Mathf.Max(SmokeTuning.NewTrailLod, 0f));
            mb.SetFloat("_TrLightReuseT", SmokeTuning.NewTrailLightEverySample ? 0.1f : 1.01f);
            // the noise at the mip of the step (0 until the read-back has shown the mips are filled): sharpening, texels per side, the coarsest level
            mb.SetVector("_TrNoiseMip", new Vector4(ShaderCache.NoiseMipsOk ? Mathf.Max(SmokeTuning.NewTrailNoiseMip, 0f) : 0f, 128f, 7f, 0f));
            mb.SetFloat("_TrShadowDbg", SmokeTuning.ShadowCastDebug);
            mb.SetFloat("_TrCostView", SmokeTuning.TrailCostDebug ? 1f : 0f);
            string trailKeyword = null;
            if (SmokeTuning.NewTrailPhysicalLight && !SmokeTuning.TrailCostDebug)
                trailKeyword = geometry.BlockCount == 1 ? SingleBlockTrailKeyword : PhysicalTrailKeyword;
            if (trailKeyword != activeTrailKeyword)
            {
                if (activeTrailKeyword != null) mat.DisableKeyword(activeTrailKeyword);
                if (trailKeyword != null) mat.EnableKeyword(trailKeyword);
                activeTrailKeyword = trailKeyword;
            }
            mb.SetFloat("_TrLightRayCulling", SmokeTuning.TrailLightRayCulling ? 1f : 0f);
            mb.SetColor("_TrSunRaw", lookSunRaw);
            mb.SetVectorArray("_TrSunH", sunByHeight);
            mb.SetVector("_TrDusk", dusk);
            mb.SetVector("_TrFlow", Vector4.zero);      // no running pattern: the shader keeps the look of pad smoke for the branch local/pad-smoke
            mb.SetVector("_TrLook6", new Vector4(SmokeTuning.NewTrailFill, 0.5f, SmokeTuning.NewTrailLightSoft, SmokeTuning.NewTrailSoftDensity ? 1f : 0f));      // y: the noise moves the edge of the fill (no straight band)
            mb.SetVector("_TrLook5", new Vector4(SmokeTuning.NewTrailSilver, SmokeTuning.NewTrailDetail, 0f, SmokeTuning.NewTrailRoundLobes));
            // KSP does not expose one shared atmospheric LUT for all render setups.
            // Use a scale height from the current body and keep the effect opt-in.
            float aerialStrength = SmokeTuning.NewTrailAerial && body.atmosphere ? SmokeTuning.AerialStrength : 0f;
            float inverseScaleHeight = 8f / Mathf.Max((float)body.atmosphereDepth, 1f);
            mb.SetVector("_TrAerial", new Vector4(1f / Mathf.Max(SmokeTuning.AerialDistance, 500f),
                aerialStrength, inverseScaleHeight, (float)body.Radius));
            mb.SetColor("_TrHaze", Color.Lerp(lookSky, lookGnd, 0.15f) * 1.15f);
            mb.SetVector("_TrLook4", new Vector4(SmokeTuning.NewTrailShadowExt, 1f, SmokeTuning.NewTrailLightReach, SmokeTuning.NewTrailSkyOcc));
            // the light of the flames on the smoke (EngineLights: by thrust, and only while an engine burns)
            EngineLights.FillSmokeLamps(lampAt, lampColour, QuaternionD.Inverse(rot), body.position, anchor, SmokeTuning.NewTrailEngineLight);
            mb.SetVectorArray("_TrLamp", lampAt);
            mb.SetVectorArray("_TrLampCol", lampColour);
            // the cloud shadow from EVE's light volume (set globally by EVE when its volumetric clouds run)
            {
                bool eveLv = SmokeTuning.NewTrailCloudShadow && Shader.GetGlobalTexture("directLightVolume") != null;
                Vector3 pc = body.position;
                mb.SetVector("_TrEve", new Vector4(eveLv ? SmokeTuning.NewTrailCloudShadowStrength : 0f, pc.x, pc.y, pc.z));
                int mv = SmokeTuning.NewTrailEveMapVariant;
                mb.SetVector("_TrEveMap", new Vector4(mv & 1, (mv >> 1) & 1, (mv >> 2) & 1, (mv >> 3) & 1));
            }
            mb.SetVector("_TrKsa", new Vector4(SmokeTuning.NewTrailPhysicalLight ? 1f : 0f, SmokeTuning.NewTrailSunBright, SmokeTuning.NewTrailSkyBright, SmokeTuning.NewTrailDarkEdge));
            mb.SetVector("_TrTone", new Vector4(SmokeTuning.NewTrailExposure, SmokeTuning.NewTrailGamma, 0f, 0f));
            mb.SetFloat("_TrGlow", SmokeTuning.NewTrailGlow);
            mb.SetVector("_TrLook3", new Vector4(Inflate, SmokeTuning.NewTrailBillow, SmokeTuning.NewTrailBillowFreq, SmokeTuning.NewTrailLightGain));
            mb.SetVector("_TrLook2", new Vector4(SmokeTuning.NewTrailSun, SmokeTuning.NewTrailAmbient, SmokeTuning.NewTrailDarkEdge, 1f));
            mb.SetColor("_TrAmbSky", lookSky); mb.SetColor("_TrAmbGnd", lookGnd); mb.SetColor("_TrSunC", lookSun); mb.SetColor("_TrShadowC", lookShadow);
            mb.SetColor("_TrTint", Color.white);
            mr.SetPropertyBlock(mb);
            SmokeRenderRegistry.SetActive(mr, true);
            if (now >= diagStamp)
            {
                // a line in the log every 5 s while a trail exists: a report that says "no smoke" can then be told apart (no nodes? nothing registered? the box far away?)
                diagStamp = now + 5f;
                Camera dc = Camera.main;
                Debug.Log(string.Format("[PlumeTrails] trail: {0} nodes, {1} segments, box {2:F0} m wide at {3:F0} m from the camera, registered={4}, density k={5:F1}",
                    n, ns, go.transform.localScale.x, dc != null ? Vector3.Distance(dc.transform.position, ctrW) : -1f, SmokeRenderRegistry.Active.Contains(mr), SmokeTuning.NewTrailDensityK));
            }
        }
        private float diagStamp;
        private readonly Vector4[] lampAt = new Vector4[EngineLights.SmokeLamps], lampColour = new Vector4[EngineLights.SmokeLamps];
        private readonly Dictionary<int, int> prevScratch = new Dictionary<int, int>();

        private static Color Neutral(Color c, float keep)
        {
            float l = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
            return new Color(Mathf.Lerp(l, c.r, keep), Mathf.Lerp(l, c.g, keep), Mathf.Lerp(l, c.b, keep), c.a);
        }

    }

    // ticks the trail once per frame (after the cameras have moved)
    public class CapsuleTrailDriver : MonoBehaviour
    {
        private bool hidden;
        private void LateUpdate()
        {
            if (!ModSettings.Enabled) { if (!hidden) { CapsuleTrail.Instance.HideWhenOff(); hidden = true; } return; }
            hidden = false;
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.T))
                TrailDump.Request();
            CapsuleTrail.Instance.Tick();
        }
        private void OnDestroy() { CapsuleTrail.Instance.ReleaseRenderer(); }
    }
}
