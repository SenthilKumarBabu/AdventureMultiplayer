using System;
using System.Collections.Generic;
using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    /// <summary>
    /// The bot's map of the level: a graph of typed moves it can re-plan on from anywhere.
    ///
    /// Built at runtime from the scene's BotRoutes (BotRoute_A/B/C from the generator, or hand
    /// placed). Every waypoint becomes a node; consecutive waypoints become an edge typed by the
    /// waypoint's action (Walk / Careful / Jump / DoubleJump; a Wait waypoint is a node flag).
    /// Where two lanes run side by side over open, hazard-free ground they are cross-linked, so a
    /// bot knocked off one line — or choosing around a crowd or a spot that killed it — can merge
    /// onto another instead of walking back.
    ///
    /// Costs are in seconds of racing time. Every node knows its base cost to the finish
    /// (reverse Dijkstra), which doubles as an exact A* heuristic: per-bot extra costs (death
    /// memory, crowding) are always ≥ 0, so the search stays optimal and very cheap.
    /// </summary>
    public sealed class BotNavGraph
    {
        public enum Move { Walk, Careful, Jump, DoubleJump, Bounce }

        public sealed class Node
        {
            public int         Id;
            public Vector3     Pos;
            public BotWaypoint Wp;
            public int         Lane;
            public int         LaneIdx;
            public float       CostToGoal = float.MaxValue;
            public readonly List<Edge> Out = new();
            public readonly List<Edge> In  = new();
            public bool IsWait => Wp.action == BotWaypoint.Action.Wait;
            public bool IsGoal;
        }

        public sealed class Edge
        {
            public Node       From, To;
            public Move       Move;
            public float      Length;
            public float      BaseCost;
            public bool       CrossLane;
            public Collider[] Hazards;   // hazards whose reach overlaps this edge (for timing)
            public bool IsJump => Move == Move.Jump || Move == Move.DoubleJump;
            public bool IsBounce => Move == Move.Bounce;
        }

        // ── Tuning ─────────────────────────────────────────────────────────────
        public const float NominalSpeed = 7f;   // m/s used to turn metres into seconds of cost

        private const float k_carefulFactor  = 0.6f;
        private const float k_jumpPenalty    = 0.6f;
        private const float k_doublePenalty  = 1.0f;
        private const float k_crossPenalty   = 0.4f;
        private const float k_waitPenalty    = 1.5f;
        private const float k_hazardPenalty  = 0.25f;
        private const float k_crossMaxDist   = 4.5f;
        private const float k_crossMaxDy     = 0.6f;
        private const float k_resumeRadius   = 15f;

        // ── Data ───────────────────────────────────────────────────────────────
        private readonly List<BotRoute> m_routes = new();
        private readonly List<Node>     m_nodes  = new();
        private readonly List<Node>[]   m_lanes;

        public IReadOnlyList<Node> Nodes => m_nodes;
        public int LaneCount => m_lanes.Length;

        // ── Scene singleton ───────────────────────────────────────────────────
        private static BotNavGraph s_current;
        private static float       s_nextBuildTry;

        /// <summary>The graph for the loaded level, built on first use. Null when the scene has no BotRoute.</summary>
        public static BotNavGraph Current
        {
            get
            {
                if (s_current != null && s_current.Valid) return s_current;
                if (s_current != null) { s_current = null; BotMotionPredictor.Clear(); }
                if (Time.time < s_nextBuildTry) return null;
                s_nextBuildTry = Time.time + 2f;
                s_current = Build();
                return s_current;
            }
        }

        private bool Valid => m_routes.Count > 0 && m_routes.TrueForAll(r => r != null);

        private BotNavGraph(List<BotRoute> routes)
        {
            m_routes.AddRange(routes);
            m_lanes = new List<Node>[routes.Count];
        }

        // ── Build ──────────────────────────────────────────────────────────────

        private static BotNavGraph Build()
        {
            var routes = new List<BotRoute>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<BotRoute>(FindObjectsSortMode.None))
                if (r.isActiveAndEnabled && r.Count > 1) routes.Add(r);
            if (routes.Count == 0) return null;
            routes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            float t0 = Time.realtimeSinceStartup;
            var g = new BotNavGraph(routes);
            g.BuildLanes();
            var hazards = CollectHazards();
            int cross = g.BuildCrossLinks(hazards);
            g.AssignHazards(hazards);
            g.ComputeCostToGoal();

            int unreachable = 0;
            foreach (var n in g.m_nodes) if (n.CostToGoal == float.MaxValue) unreachable++;
            Debug.Log($"[BotNavGraph] Built from {routes.Count} route(s): {g.m_nodes.Count} nodes, " +
                      $"{cross} cross-lane links, {hazards.Count} hazards, {unreachable} dead-end nodes " +
                      $"in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms.");
            return g;
        }

        private void BuildLanes()
        {
            for (int l = 0; l < m_routes.Count; l++)
            {
                var pts  = m_routes[l].Points;
                var lane = new List<Node>(pts.Length);
                for (int i = 0; i < pts.Length; i++)
                {
                    var n = new Node { Id = m_nodes.Count, Pos = pts[i].transform.position, Wp = pts[i], Lane = l, LaneIdx = i };
                    m_nodes.Add(n);
                    lane.Add(n);
                }
                lane[lane.Count - 1].IsGoal = true;
                m_lanes[l] = lane;

                for (int i = 0; i + 1 < lane.Count; i++)
                    AddEdge(lane[i], lane[i + 1], MoveOf(lane[i].Wp.action), false);
            }
        }

        private static Move MoveOf(BotWaypoint.Action a) => a switch
        {
            BotWaypoint.Action.Careful    => Move.Careful,
            BotWaypoint.Action.Jump       => Move.Jump,
            BotWaypoint.Action.DoubleJump => Move.DoubleJump,
            BotWaypoint.Action.Bounce     => Move.Bounce,
            _                             => Move.Walk,
        };

        private Edge AddEdge(Node a, Node b, Move move, bool cross)
        {
            float len  = Vector3.Distance(a.Pos, b.Pos);
            float cost = move == Move.Careful ? len / (NominalSpeed * k_carefulFactor) : len / NominalSpeed;
            if (move == Move.Jump)       cost += k_jumpPenalty;
            if (move == Move.DoubleJump) cost += k_doublePenalty;
            if (cross)                   cost += k_crossPenalty;
            if (a.IsWait)                cost += k_waitPenalty;

            var e = new Edge { From = a, To = b, Move = move, Length = len, BaseCost = cost, CrossLane = cross };
            a.Out.Add(e);
            b.In.Add(e);
            return e;
        }

        // Open running ground on both sides of a node: walked into AND out of, no wait.
        private bool IsOpenGround(Node n)
        {
            if (n.Wp.action != BotWaypoint.Action.Walk) return false;
            if (n.LaneIdx == 0) return true;
            return m_lanes[n.Lane][n.LaneIdx - 1].Wp.action == BotWaypoint.Action.Walk;
        }

        private int BuildCrossLinks(List<HazardInfo> hazards)
        {
            if (m_lanes.Length < 2) return 0;
            int count = 0;
            foreach (var a in m_nodes)
            {
                if (!IsOpenGround(a)) continue;
                for (int l = 0; l < m_lanes.Length; l++)
                {
                    if (l == a.Lane) continue;
                    Node best = null;
                    float bestD = k_crossMaxDist;
                    Vector3 forward = a.LaneIdx + 1 < m_lanes[a.Lane].Count
                        ? Flat(m_lanes[a.Lane][a.LaneIdx + 1].Pos - a.Pos).normalized : Vector3.zero;
                    foreach (var b in m_lanes[l])
                    {
                        if (Mathf.Abs(b.Pos.y - a.Pos.y) > k_crossMaxDy) continue;
                        if (Vector3.Dot(Flat(b.Pos - a.Pos), forward) < -0.25f) continue;
                        float d = Flat(b.Pos - a.Pos).magnitude;
                        if (d < bestD && IsOpenGround(b)) { bestD = d; best = b; }
                    }
                    // Lane merges have no authored take-off or timing gate. A clear
                    // current pose is insufficient inside a spinner's swept area.
                    bool swept = best != null && hazards.Exists(h => BotRotatingLogPlanner.Handles(h.Col) &&
                        DistToSegment(h.Centre, a.Pos, best.Pos) < h.Reach);
                    if (best != null && !swept && WalkableBetween(a.Pos, best.Pos))
                    {
                        AddEdge(a, best, Move.Walk, true);
                        count++;
                    }
                }
            }
            return count;
        }

        private static readonly RaycastHit[] s_rayHits = new RaycastHit[8];

        /// <summary>A straight walk from a to b: nothing solid in the way, static ground the whole way.</summary>
        public static bool WalkableBetween(Vector3 a, Vector3 b, float maxDrop = 1.2f)
        {
            Vector3 up = Vector3.up * 0.9f;
            Vector3 d  = (b + up) - (a + up);
            float len  = d.magnitude;
            if (len > 0.01f)
            {
                int n = Physics.RaycastNonAlloc(a + up, d / len, s_rayHits, len,
                                                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    if (s_rayHits[i].collider != null && s_rayHits[i].collider.GetComponentInParent<Player>() == null)
                        return false;
            }

            int steps = Mathf.Max(1, Mathf.CeilToInt(len / 0.75f));
            for (int s = 0; s <= steps; s++)
            {
                Vector3 p = Vector3.Lerp(a, b, s / (float)steps);
                if (!BotWorld.TryGetGround(p, maxDrop + 1f, out var g)) return false;
                if (p.y - g.point.y > maxDrop) return false;
                if (BotWorld.IsHazard(g.collider) || BotWorld.IsRideablePlatform(g.collider)) return false;
            }
            return true;
        }

        // ── Hazards ───────────────────────────────────────────────────────────

        private struct HazardInfo { public Collider Col; public Vector3 Centre; public float Reach; }

        // Every hazard collider with a sphere that contains everywhere it can sweep: centred on
        // the transform that moves it, radius out to the far corner of its bounds (+ slack for
        // sliding hazards).
        private static List<HazardInfo> CollectHazards()
        {
            var list = new List<HazardInfo>();
            foreach (var c in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (!c.enabled || c.isTrigger || !BotWorld.IsHazard(c)) continue;
                Transform pivot = MotionPivot(c);
                Vector3 centre = pivot.position;
                Bounds b = c.bounds;
                float reach = Vector3.Distance(centre, b.center) + b.extents.magnitude + 1.5f;
                list.Add(new HazardInfo { Col = c, Centre = centre, Reach = reach });
            }
            return list;
        }

        private static Transform MotionPivot(Collider c)
        {
            Component m = (Component)c.GetComponentInParent<ithappy.rc.IPredictableMotion>();
            if (m == null) m = c.GetComponentInParent<ithappy.RotationScript>();
            if (m == null) m = c.GetComponentInParent<ithappy.OscillateRotation>();
            if (m == null) m = c.GetComponentInParent<RandomStoneFall>();
            return m != null ? m.transform : c.transform;
        }

        private void AssignHazards(List<HazardInfo> hazards)
        {
            var tmp = new List<Collider>();
            foreach (var n in m_nodes)
                foreach (var e in n.Out)
                {
                    tmp.Clear();
                    foreach (var h in hazards)
                        if (DistToSegment(h.Centre, e.From.Pos, e.To.Pos) <= h.Reach + 0.6f) tmp.Add(h.Col);
                    e.Hazards = tmp.ToArray();
                    e.BaseCost += tmp.Count > 0 ? k_hazardPenalty * Mathf.Min(tmp.Count, 4) : 0f;
                }
        }

        // ── Costs & search ─────────────────────────────────────────────────────

        private void ComputeCostToGoal()
        {
            var heap = new MinHeap();
            foreach (var n in m_nodes)
                if (n.IsGoal) { n.CostToGoal = 0f; heap.Push(n.Id, 0f); }

            while (heap.Count > 0)
            {
                var n = m_nodes[heap.Pop(out float c)];
                if (c > n.CostToGoal) continue;
                foreach (var e in n.In)
                {
                    float nc = c + e.BaseCost;
                    if (nc < e.From.CostToGoal) { e.From.CostToGoal = nc; heap.Push(e.From.Id, nc); }
                }
            }
        }

        private float[] m_g;
        private Edge[]  m_via;

        /// <summary>
        /// Cheapest path from <paramref name="start"/> to any lane end, with per-bot
        /// <paramref name="extraCost"/> (must be ≥ 0) added to each edge. Returns false when the
        /// finish can't be reached from there.
        /// </summary>
        public bool FindPath(Node start, Func<Edge, float> extraCost, List<Edge> result)
        {
            result.Clear();
            if (start == null || start.CostToGoal == float.MaxValue) return false;

            int n = m_nodes.Count;
            if (m_g == null || m_g.Length != n) { m_g = new float[n]; m_via = new Edge[n]; }
            for (int i = 0; i < n; i++) { m_g[i] = float.MaxValue; m_via[i] = null; }

            var open = new MinHeap();
            m_g[start.Id] = 0f;
            open.Push(start.Id, start.CostToGoal);
            Node goal = null;

            while (open.Count > 0)
            {
                var cur = m_nodes[open.Pop(out _)];
                if (cur.IsGoal) { goal = cur; break; }
                float gc = m_g[cur.Id];
                foreach (var e in cur.Out)
                {
                    if (e.To.CostToGoal == float.MaxValue) continue;
                    float ng = gc + e.BaseCost + Mathf.Max(0f, extraCost?.Invoke(e) ?? 0f);
                    if (ng >= m_g[e.To.Id]) continue;
                    m_g[e.To.Id]   = ng;
                    m_via[e.To.Id] = e;
                    open.Push(e.To.Id, ng + e.To.CostToGoal);
                }
            }
            if (goal == null) return false;

            for (var e = m_via[goal.Id]; e != null; e = m_via[e.From.Id]) result.Add(e);
            result.Reverse();
            return true;
        }

        /// <summary>
        /// Where a bot at <paramref name="pos"/> should (re)join the graph: the node that
        /// minimises walk-time-to-it + cost-to-finish, among nodes it can walk to in a straight
        /// line over solid ground. Falls back to the nearest node. With
        /// <paramref name="closest"/>, ranks by distance alone (used when a rejoin attempt failed).
        /// </summary>
        public Node FindResumeNode(Vector3 pos, bool closest = false, Edge progress = null, Node stopAt = null)
        {
            var cands = new List<(Node n, float score)>();
            Node nearest = null;
            float nearestD = float.MaxValue;
            foreach (var n in m_nodes)
            {
                if (n.CostToGoal == float.MaxValue) continue;
                if (!BotRouteProgress.CanResumeAt(n, pos, progress)) continue;
                if (stopAt != null && (n.Lane == stopAt.Lane
                    ? n.LaneIdx > stopAt.LaneIdx : n.CostToGoal + 0.25f < stopAt.CostToGoal)) continue;
                float wd = WeightedDist(pos, n.Pos);
                if (wd < nearestD) { nearestD = wd; nearest = n; }
                float dy = n.Pos.y - pos.y;
                if (wd > k_resumeRadius || dy > 1.5f || dy < -4f) continue;
                cands.Add((n, closest ? wd : wd / NominalSpeed + n.CostToGoal));
            }
            cands.Sort((a, b) => a.score.CompareTo(b.score));

            int checks = 0;
            foreach (var (n, _) in cands)
            {
                if (WeightedDist(pos, n.Pos) < 1.5f || WalkableBetween(pos, n.Pos, 4f)) return n;
                if (++checks >= 8) break;
            }
            return nearest;
        }

        /// <summary>Recover toward the next checkpoint on any safely reachable lane.</summary>
        public Node FindCheckpointResumeNode(Vector3 pos, Vector3 checkpoint, Edge progress)
        {
            // Limit each lane to its checkpoint approach. Nearby nodes on the next
            // section must not let a rejoin cut past an unregistered checkpoint.
            var limits = new Dictionary<int, Node>();
            foreach (var n in m_nodes)
                if (!limits.TryGetValue(n.Lane, out var limit) ||
                    WeightedDist(n.Pos, checkpoint) < WeightedDist(limit.Pos, checkpoint)) limits[n.Lane] = n;

            float remaining = Flat(checkpoint - pos).magnitude;
            var candidates = new List<(Node node, float score)>();
            foreach (var n in m_nodes)
            {
                if (n.CostToGoal == float.MaxValue || n.LaneIdx > limits[n.Lane].LaneIdx) continue;
                if (progress != null && n.CostToGoal > progress.From.CostToGoal + .25f) continue;
                float distance = WeightedDist(pos, n.Pos);
                float toCheckpoint = Flat(checkpoint - n.Pos).magnitude;
                if (distance > k_resumeRadius || toCheckpoint >= remaining - .1f) continue;
                candidates.Add((n, toCheckpoint + distance * .2f));
            }
            candidates.Sort((a, b) => a.score.CompareTo(b.score));
            foreach (var candidate in candidates)
                // Normalize the root to the floor and require both continuous support
                // and capsule clearance. Actual jumps/gates at the selected node are
                // still executed by the new plan's entry action.
                if (BotPickupPlanner.CanWalk(pos, candidate.node.Pos)) return candidate.node;
            return null;
        }

        /// <summary>Closest point on an edge to p, as a 0..1 fraction along it.</summary>
        public static float Progress(Edge e, Vector3 p)
        {
            Vector3 a = Flat(e.From.Pos), ab = Flat(e.To.Pos) - a;
            return ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(Flat(p) - a, ab) / ab.sqrMagnitude) : 1f;
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        public static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        // Height counts double: a node passing over/under the bot is not "where it is".
        public static float WeightedDist(Vector3 p, Vector3 q)
        {
            Vector3 d = p - q;
            return Mathf.Sqrt(d.x * d.x + d.z * d.z + 4f * d.y * d.y);
        }

        public static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        private sealed class MinHeap
        {
            private readonly List<(int item, float pri)> m_h = new();
            public int Count => m_h.Count;

            public void Push(int item, float pri)
            {
                m_h.Add((item, pri));
                int i = m_h.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (m_h[p].pri <= m_h[i].pri) break;
                    (m_h[p], m_h[i]) = (m_h[i], m_h[p]);
                    i = p;
                }
            }

            public int Pop(out float pri)
            {
                var top = m_h[0];
                int last = m_h.Count - 1;
                m_h[0] = m_h[last];
                m_h.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1, r = l + 1, s = i;
                    if (l < m_h.Count && m_h[l].pri < m_h[s].pri) s = l;
                    if (r < m_h.Count && m_h[r].pri < m_h[s].pri) s = r;
                    if (s == i) break;
                    (m_h[s], m_h[i]) = (m_h[i], m_h[s]);
                    i = s;
                }
                pri = top.pri;
                return top.item;
            }
        }
    }
}
