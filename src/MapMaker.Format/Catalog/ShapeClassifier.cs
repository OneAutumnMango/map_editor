using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Format.Catalog
{
    /// <summary>Piece families of the catalog tree (top level). Order = display order.</summary>
    public static class PieceFamilies
    {
        public const string Straight = "Straight";
        public const string Curve = "Curve";
        public const string Slope = "Slope";
        public const string Bank = "Bank/Wall-ride";
        public const string Junction = "Junction";
        public const string Pipe = "Tunnel/Pipe";
        public const string Structure = "Structure";
        public const string Obstacle = "Obstacle";
        public const string Special = "Special";
        public const string Scenery = "Scenery";
        /// <summary>Game obstacles (checkpoints and traps), see <see cref="ObstacleIds"/>.</summary>
        public const string Traps = "Traps";
        /// <summary>The map maker's own assets, see <see cref="AssetIds"/>.</summary>
        public const string SignsDecor = "Signs & Decor";

        public static readonly IReadOnlyList<string> Ordered = new[]
            { Straight, Curve, Slope, Bank, Junction, Pipe, Structure, Obstacle, Special, Traps, SignsDecor, Scenery };

        /// <summary>Sort rank of a family name (unknown names sort last).</summary>
        public static int Rank(string family)
        {
            for (int i = 0; i < Ordered.Count; i++) if (Ordered[i] == family) return i;
            return Ordered.Count;
        }
    }

    /// <summary>
    /// Raycast height profile of one tile mesh at one scale, in the canonical upright frame
    /// (rotation Euler(270,0,0)). Same layout as the <c>[Debug] DumpScenes</c> profiles:
    /// row 0 is the +Z edge ("N"), column 0 the -X edge ("W").
    /// </summary>
    public sealed class ShapeProfile
    {
        /// <summary>Mesh name, e.g. <c>R001B101</c> or <c>Border016B101</c>.</summary>
        public string Mesh;
        /// <summary>lossyScale of the instance (100 = import scale).</summary>
        public float ScaleX = 100, ScaleY = 100, ScaleZ = 100;
        /// <summary>Combined collider bounds size in metres (canonical frame).</summary>
        public float SizeX, SizeY, SizeZ;
        /// <summary>Cell size along X in metres (the classifier uses it for both axes).</summary>
        public float Cell = 1f;
        /// <summary>[row, col]: road height above the bounds bottom, or null where the road collider is not hit.</summary>
        public float?[,] Height;
        /// <summary>[row, col]: true where only a nested Border collider is hit.</summary>
        public bool[,] Border;
        /// <summary>False when the tile has no road collider (nothing could be measured).</summary>
        public bool HasCollider = true;

        public int Rows => Height?.GetLength(0) ?? 0;
        public int Cols => Height?.GetLength(1) ?? 0;
    }

    public struct ShapeResult
    {
        public string Family;
        public string Label;
        public ShapeResult(string family, string label) { Family = family; Label = label; }
        public override string ToString() => Family + " / " + Label;
    }

    /// <summary>
    /// Deterministic shape rule set from <c>docs/notes/level-contents.md</c> (c), ported 1:1 from the
    /// prototype that produced the notes' tables, plus a small manual override table.
    /// </summary>
    public static class ShapeClassifier
    {
        /// <summary>
        /// Manual overrides keyed by full mesh name or by shape code (full name wins). Not applied to
        /// stretched instances (rule 2), which stay Structure.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, ShapeResult> Overrides = new Dictionary<string, ShapeResult>(StringComparer.Ordinal)
        {
            ["R000B000"] = new ShapeResult(PieceFamilies.Special, "Dead end / cap"),          // rounded end read as a 2nd opening
            ["R060"] = new ShapeResult(PieceFamilies.Obstacle, "Mound quarter (banked corner)"), // Sand storm mounds: 4 rotations + inverted copy
            ["R109"] = new ShapeResult(PieceFamilies.Obstacle, "Pyramid face (wedge)"),
            ["R110"] = new ShapeResult(PieceFamilies.Obstacle, "Pyramid face (wedge)"),
            ["R123"] = new ShapeResult(PieceFamilies.Special, "Winding ridge (convex)"),      // read as a junction
            ["R162"] = new ShapeResult(PieceFamilies.Pipe, "Pipe section with side cut-outs"), // read as a junction
            ["R170"] = new ShapeResult(PieceFamilies.Pipe, "Pipe outer bend R40"),           // read as a flat curve
            ["R173"] = new ShapeResult(PieceFamilies.Special, "Rail / bar (curved R6)"),     // read as a curve
        };

        public const string StretchedLabel = "Stretched instance (non-uniform scale)";

        /// <summary>Rules plus overrides.</summary>
        public static ShapeResult Classify(ShapeProfile p)
        {
            var r = ClassifyRules(p);
            if (r.Label == StretchedLabel || p.Mesh == null) return r;
            if (Overrides.TryGetValue(p.Mesh, out var o)) return o;
            if (Overrides.TryGetValue(PieceIds.ShapeCode(p.Mesh), out o)) return o;
            return r;
        }

        private sealed class Run { public string Side; public int A, B, N; public double W, Ctr, H; }

        /// <summary>The rule set alone (no overrides).</summary>
        public static ShapeResult ClassifyRules(ShapeProfile p)
        {
            string name = p.Mesh ?? "";
            if (name.StartsWith("Border", StringComparison.Ordinal)) return R(PieceFamilies.Structure, "Border wall/post (standalone)");
            double s0 = Math.Abs(p.ScaleX), s1 = Math.Abs(p.ScaleY), s2 = Math.Abs(p.ScaleZ);
            double smin = Math.Min(s0, Math.Min(s1, s2)), smax = Math.Max(s0, Math.Max(s1, s2));
            if (smin <= 0 || smax / smin > 1.5) return R(PieceFamilies.Structure, StretchedLabel);
            if (!p.HasCollider || p.Height == null) return R(PieceFamilies.Structure, "no road surface");

            // Work in doubles rounded back to the measured decimals (floats like 1.7f would shift threshold tests).
            double c = p.Cell > 0 ? D(p.Cell) : 1;
            double sx = D(p.SizeX), sy = D(p.SizeY), sz = D(p.SizeZ);
            int nz = p.Rows, nx = p.Cols;
            var H = new double?[nz, nx];
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++) if (p.Height[z, x].HasValue) H[z, x] = D(p.Height[z, x].Value);
            bool Bd(int z, int x) => p.Border != null && p.Border[z, x];

            var road = new List<double>();
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++) if (H[z, x].HasValue) road.Add(H[z, x].Value);
            if (road.Count == 0) return R(PieceFamilies.Structure, "no road surface");
            if (Math.Max(sy, Math.Min(sx, sz)) <= 3.5 && Math.Max(sx, sz) >= 6) return R(PieceFamilies.Special, "Rail / bar");
            if (Math.Min(sx, sz) <= 1.5) return R(PieceFamilies.Structure, "Thin wall / plate");
            bool anyBorder = false;
            for (int z = 0; z < nz; z++) for (int x = 0; x < nx; x++) anyBorder |= Bd(z, x);
            if (sy >= 2.0 && sy <= 3.5 && (double)road.Count / (nx * nz) < 0.35 && !anyBorder) return R(PieceFamilies.Special, "Rail / bar (curved)");
            double hr = road.Max() - road.Min();

            var edges = new Dictionary<string, double?[]>
            {
                ["N"] = Enumerable.Range(0, nx).Select(x => H[0, x]).ToArray(),
                ["S"] = Enumerable.Range(0, nx).Select(x => H[nz - 1, x]).ToArray(),
                ["W"] = Enumerable.Range(0, nz).Select(z => H[z, 0]).ToArray(),
                ["E"] = Enumerable.Range(0, nz).Select(z => H[z, nx - 1]).ToArray(),
            };
            string[] sides = { "N", "S", "W", "E" };
            int minrun = Math.Max(1, (int)Math.Ceiling(3.0 / c - 1e-6));
            var er = sides.ToDictionary(s => s, s => Runs(s, edges[s], minrun, c));
            var full = sides.Where(s => er[s].Any(r => r.N >= 0.8 * edges[s].Length)).ToList();

            // Border cells in the outer two rows / columns (the prototype's tuple may repeat rows on tiny grids).
            int bNS = 0, bWE = 0;
            foreach (int z in new[] { 0, 1, nz - 2, nz - 1 })
                if (z >= 0 && z < nz) for (int x = 0; x < nx; x++) if (Bd(z, x)) bNS++;
            foreach (int x in new[] { 0, 1, nx - 2, nx - 1 })
                if (x >= 0 && x < nx) for (int z = 0; z < nz; z++) if (Bd(z, x)) bWE++;

            double[] Prof(char axis)
            {
                if (axis == 'x')
                    return Enumerable.Range(0, nx).Select(x => Mean(Enumerable.Range(0, nz).Select(z => H[z, x]))).ToArray();
                return Enumerable.Range(0, nz).Select(z => Mean(Enumerable.Range(0, nx).Select(x => H[z, x]))).ToArray();
            }

            List<Run> ops;
            if (full.Count >= 3)
            {
                char axis;
                if (bNS > 0 || bWE > 0) axis = bNS >= bWE ? 'x' : 'z';
                else
                {
                    var (dX, cX) = Shape(Prof('x'));
                    var (dZ, cZ) = Shape(Prof('z'));
                    if (Math.Abs(cZ) >= 1.5 && dX < 0.5) axis = 'x';
                    else if (Math.Abs(cX) >= 1.5 && dZ < 0.5) axis = 'z';
                    else if (Math.Max(dX, dZ) >= 0.5) axis = dX >= dZ ? 'x' : 'z';
                    else axis = sx >= sz ? 'x' : 'z';
                }
                ops = new List<Run>();
                foreach (var s in axis == 'x' ? new[] { "W", "E" } : new[] { "S", "N" })
                    if (er[s].Count > 0) ops.Add(er[s][0]);
            }
            else
            {
                double Depth(string s, Run r)
                {
                    double tot = 0;
                    for (int i = r.A; i < r.B; i++)
                    {
                        int d = 0;
                        while (true)
                        {
                            int x, z;
                            switch (s)
                            {
                                case "N": x = i; z = d; break;
                                case "S": x = i; z = nz - 1 - d; break;
                                case "W": x = d; z = i; break;
                                default: x = nx - 1 - d; z = i; break;
                            }
                            if (x < 0 || x >= nx || z < 0 || z >= nz || !H[z, x].HasValue) break;
                            d++;
                        }
                        tot += d;
                    }
                    return tot / Math.Max(1, r.B - r.A);
                }
                bool Touches(string s, Run r, bool lo) => (r.A == 0 && lo) || (r.B == edges[s].Length && !lo);
                bool CornerLo(string s, string t) => s == "N" || s == "S" ? t == "W" : t == "N";

                ops = new List<Run>();
                foreach (var s in sides)
                    foreach (var r in er[s])
                    {
                        bool drop = false;
                        foreach (var t in s == "W" || s == "E" ? new[] { "N", "S" } : new[] { "W", "E" })
                        {
                            if (!Touches(s, r, CornerLo(s, t))) continue;
                            foreach (var r2 in er[t])
                            {
                                if (!Touches(t, r2, CornerLo(t, s))) continue;
                                bool fullR = r.N >= 0.8 * edges[s].Length, fullR2 = r2.N >= 0.8 * edges[t].Length;
                                if (fullR) continue;
                                if (fullR2 || Depth(t, r2) > Depth(s, r)) drop = true;
                            }
                        }
                        if (!drop) ops.Add(r);
                    }
            }

            // Roughness: mean |discrete Laplacian| per cell over full interior cells.
            var lap = new List<double>();
            for (int z = 1; z < nz - 1; z++)
                for (int x = 1; x < nx - 1; x++)
                {
                    var n = new[] { H[z, x], H[z - 1, x], H[z + 1, x], H[z, x - 1], H[z, x + 1] };
                    if (n.All(v => v.HasValue)) lap.Add(Math.Abs(4 * n[0].Value - n[1].Value - n[2].Value - n[3].Value - n[4].Value));
                }
            double rough = (lap.Count > 0 ? lap.Average() : 0) / c;
            if (bNS == 0 && bWE == 0 && rough > 1.0) return R(PieceFamilies.Special, "Terrain / rock (irregular)");

            if (ops.Count == 0) return hr >= 3 ? R(PieceFamilies.Obstacle, "Block") : R(PieceFamilies.Special, "Plate");
            if (ops.Count == 1)
            {
                char ax = ops[0].Side == "W" || ops[0].Side == "E" ? 'x' : 'z';
                if (Shape(Prof(ax == 'x' ? 'z' : 'x')).mid >= 1.5 && Shape(Prof(ax)).ends < 2) return R(PieceFamilies.Pipe, "Pipe end cap");
                return hr >= 3 ? R(PieceFamilies.Obstacle, "Wedge / pyramid face") : R(PieceFamilies.Special, "Dead end / cap");
            }
            if (ops.Count >= 3) return R(PieceFamilies.Junction, ops.Count + "-way split/merge");
            Run a = ops[0], b = ops[1];
            if (a.Side == b.Side) return R(PieceFamilies.Junction, "Split on one side");
            double dh = Math.Abs(a.H - b.H);

            if (Opposite(a.Side) == b.Side)
            {
                char ax = a.Side == "W" || a.Side == "E" ? 'x' : 'z';
                double L = ax == 'x' ? sx : sz;
                int nAlong = ax == 'x' ? nx : nz, nCross = ax == 'x' ? nz : nx;
                double? At(int i, int j) => ax == 'x' ? H[j, i] : H[i, j];
                if (Math.Max(a.W, b.W) / Math.Min(a.W, b.W) >= 1.5) return R(PieceFamilies.Straight, "Width change (funnel)");
                if (Math.Abs(a.Ctr - b.Ctr) >= 0.25 * Math.Max(a.W, b.W)) return R(PieceFamilies.Curve, "S-bend / lane shift");
                var (_, cc) = Shape(Prof(ax == 'x' ? 'z' : 'x'));
                var along = Prof(ax);
                var (_, ac) = Shape(along);
                if (cc >= 1.5) return R(PieceFamilies.Pipe, "Pipe outer (convex) straight");
                var crs = new double[nAlong];
                for (int i = 0; i < nAlong; i++)
                {
                    var v = Enumerable.Range(0, nCross).Select(j => At(i, j)).Where(h => h.HasValue).Select(h => h.Value).ToList();
                    crs[i] = v.Count > 0 ? v.Max() - v.Min() : 0;
                }
                double crossr = crs.Max();
                if (crossr >= 3 && Math.Abs(crs[0] - crs[nAlong - 1]) >= 2 && crossr > dh) return R(PieceFamilies.Bank, "Bank transition (camber changes along)");
                if (crossr >= 1.0 && crossr > dh) return crossr >= 3 ? R(PieceFamilies.Bank, "Banked straight") : R(PieceFamilies.Bank, "Camber (cross-slope)");
                if (dh >= 0.5)
                {
                    double g = dh / L * 100;
                    if (g >= 60) return R(PieceFamilies.Bank, "Quarter-pipe / wall climb");
                    var al = along.Where(v => !double.IsNaN(v)).ToList();
                    double dev = al[al.Count / 2] - (al[0] + al[al.Count - 1]) / 2;
                    string sh = Math.Abs(dev) < 0.15 * dh ? "linear" : "eased";
                    string steep = g >= 30 ? "steep" : g >= 15 ? "medium" : "gentle";
                    return R(PieceFamilies.Slope, $"{steep} {Fmt0(g)}% {sh}");
                }
                if (ac >= 0.5) return R(PieceFamilies.Straight, "Bump / crest");
                if (ac <= -0.5) return R(PieceFamilies.Straight, "Dip");
                return R(PieceFamilies.Straight, "Flat");
            }

            // Adjacent edges: a curve around the shared corner.
            string radius = "R" + Fmt0(Math.Round(Math.Max(sx, sz) / 10.0) * 10);
            bool hasN = a.Side == "N" || b.Side == "N", hasW = a.Side == "W" || b.Side == "W";
            int cz = hasN ? 0 : nz - 1, cx = hasW ? 0 : nx - 1;
            int m = Math.Max(nx, nz);
            var diag = new List<double>();
            for (int k = 0; k < m; k++)
            {
                int x = (int)Math.Round(cx + (cx == 0 ? 1 : -1) * k * (nx - 1) / (double)Math.Max(1, m - 1), MidpointRounding.ToEven);
                int z = (int)Math.Round(cz + (cz == 0 ? 1 : -1) * k * (nz - 1) / (double)Math.Max(1, m - 1), MidpointRounding.ToEven);
                if (H[z, x].HasValue) diag.Add(H[z, x].Value);
            }
            if (diag.Count >= 3)
            {
                double e = (diag[0] + diag[diag.Count - 1]) / 2;
                double mm = Slice(diag, diag.Count / 3, 2 * diag.Count / 3 + 1).Max();
                if (mm - e >= 1.5) return R(PieceFamilies.Pipe, "Pipe outer bend " + radius);
                double range = diag.Max() - diag.Min();
                if (range >= 1.5 && range > dh + 1) return R(PieceFamilies.Bank, "Banked curve " + radius);
            }
            if (dh >= 0.5) return R(PieceFamilies.Curve, $"{radius} sloped {Fmt0(dh)}m");
            return R(PieceFamilies.Curve, radius + " flat");
        }

        private static ShapeResult R(string f, string l) => new ShapeResult(f, l);

        private static string Opposite(string s) => s == "N" ? "S" : s == "S" ? "N" : s == "W" ? "E" : "W";

        private static string Fmt0(double v) =>
            Math.Round(Math.Round(v, 6), MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture);

        private static List<Run> Runs(string side, double?[] line, int minrun, double c)
        {
            var o = new List<Run>();
            int i = 0;
            while (i < line.Length)
            {
                if (!line[i].HasValue) { i++; continue; }
                int j = i;
                double sum = 0;
                while (j < line.Length && line[j].HasValue) { sum += line[j].Value; j++; }
                if (j - i >= minrun)
                    o.Add(new Run { Side = side, A = i, B = j, N = j - i, W = (j - i) * c, Ctr = (i + j) / 2.0 * c, H = sum / (j - i) });
                i = j;
            }
            return o;
        }

        private static double D(float v) => Math.Round((double)v, 4);

        private static double Mean(IEnumerable<double?> v)
        {
            double s = 0; int n = 0;
            foreach (var x in v) if (x.HasValue) { s += x.Value; n++; }
            return n == 0 ? double.NaN : s / n;
        }

        // (|last - first|, max of the middle third - mean of the ends) over the non-NaN values.
        private static (double ends, double mid) Shape(double[] pr)
        {
            var v = pr.Where(x => !double.IsNaN(x)).ToList();
            if (v.Count < 3) return (0, 0);
            double e = (v[0] + v[v.Count - 1]) / 2;
            double m = Slice(v, v.Count / 3, 2 * v.Count / 3 + 1).Max();
            return (Math.Abs(v[v.Count - 1] - v[0]), m - e);
        }

        private static IEnumerable<double> Slice(List<double> v, int from, int to)
        {
            for (int i = from; i < Math.Min(to, v.Count); i++) yield return v[i];
        }
    }
}
