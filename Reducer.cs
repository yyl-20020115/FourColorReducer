using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FourColorReducer
{
    /// <summary>Thrown where the original C program called exit(code).</summary>
    internal sealed class FatalException : Exception
    {
        public int Code { get; }
        public bool ToStderr { get; }
        public bool SuppressMessage { get; }

        public FatalException(int code, string message, bool toStderr = false, bool suppressMessage = false) : base(message)
        {
            Code = code;
            ToStderr = toStderr;
            SuppressMessage = suppressMessage;
        }
    }

    /// <summary>
    /// Faithful C# translation of reduce.c (Robertson, Sanders, Seymour,
    /// Thomas, "Reducibility in the Four-Color Theorem", version 1, 8 May
    /// 1995).  It verifies that every configuration in unavoidable.conf is
    /// D-reducible, either directly or via the supplied contraction.
    ///
    /// The original 1-based array conventions and 8-bit "char" bitmaps are
    /// preserved exactly; byte arithmetic is masked explicitly where the C
    /// code relied on char truncation.
    /// </summary>
    internal static class Reducer
    {
        private const int VERTS = 27;   // max vertices in a free completion + 1
        private const int DEG = 13;     // max degree + 1
        private const int EDGES = 62;   // max edges in a free completion + 1
        private const int MAXRING = 14;

        private static readonly int[] SimatchNumber =
        {
            0, 0, 1, 3, 10, 30, 95, 301, 980, 3228, 10797, 36487,
            124542, 428506, 1485003
        };

        // power[i] = 3^(i-1), for i > 0  (as in the C source)
        private static readonly int[] power = new int[17];

        // Per-configuration state (the C program's globals / local buffers).
        private static readonly int[,] graph = new int[VERTS, DEG];
        private static readonly int[,] edgeno = new int[VERTS, VERTS];
        private static readonly int[,] angle = new int[EDGES, 5];
        private static readonly int[,] diffangle = new int[EDGES, 5];
        private static readonly int[,] sameangle = new int[EDGES, 5];
        private static readonly int[] contract = new int[EDGES + 1];

        // matchweight[a][b][0..3]; weight[i] aliases one of those rows.
        private static readonly int[][][] matchweight = new int[16][][];
        private static readonly int[][] weight = new int[10][];

        // Recursion-local "interval" arrays, indexed by recursion depth.
        private static readonly int[] interval = new int[10];
        private static readonly int[][] newIntervals = new int[10][];

        // checkreality / stillreal scratch space.
        private static readonly int[] choice = new int[10];
        private static readonly int[] sum = new int[64];
        private static readonly int[] twisted = new int[64];
        private static readonly int[] untwisted = new int[64];
        private static int ntwisted, nuntwisted;

        // findlive / checkcontract scratch space.
        private static readonly int[] liveC = new int[EDGES];
        private static readonly int[] forbiddenLive = new int[EDGES];
        private static readonly int[] contractC = new int[EDGES];
        private static readonly int[] forbiddenContract = new int[EDGES];
        private static readonly int[] weight5 = new int[5];
        private static readonly int[] neighbour = new int[VERTS];

        // Bitmaps: "live" is indexed by colouring code, "real" by signed
        // matching number.  In C both are char arrays.
        private static byte[] live;
        private static byte[] real;

        private static string lastName = "";

        public static TextWriter Out = Console.Out;

        static Reducer()
        {
            for (int a = 0; a < 16; a++)
            {
                matchweight[a] = new int[16][];
                for (int b = 0; b < 16; b++)
                    matchweight[a][b] = new int[4];
            }
            for (int i = 0; i < 10; i++)
                newIntervals[i] = new int[10];
        }

        public static void Run(string file)
        {
            using (var fp = new StreamReader(file))
            {
                power[1] = 1;
                for (int i = 2; i < 17; i++)
                    power[i] = 3 * power[i - 1];

                // Same allocation strategy as main(): one pair of buffers for
                // all configurations.  Slightly larger than the C allocation
                // so that no valid index can fall past the end.
                live = new byte[(power[MAXRING + 1] + 1) / 2 + 16];
                real = new byte[SimatchNumber[MAXRING] / 8 + 16];

                int count = 0;
                while (!ReadConf(fp))
                {
                    FindAngles();

                    int ring = graph[0, 1];
                    if (ring > MAXRING)
                        Die(43, "Ring-size bigger than " + MAXRING.ToString(CultureInfo.InvariantCulture));

                    int ncodes = (power[ring] + 1) / 2;
                    for (int i = 0; i < ncodes; i++)
                        live[i] = 1;

                    int nlive = FindLive(ncodes);

                    int nchar = SimatchNumber[ring] / 8 + 1;
                    for (int i = 0; i <= nchar; i++)
                        real[i] = 255;

                    do
                    {
                        TestMatch(ring, nchar);
                    }
                    while (UpdateLive(ncodes, ref nlive) != 0);

                    CheckContract(nlive);
                    count++;
                }

                Out.WriteLine("Reducibility of " + count.ToString(CultureInfo.InvariantCulture) +
                              " configurations verified");
            }
        }

        private static void Die(int code, string message)
        {
            throw new FatalException(code, message);
        }

        // ------------------------------------------------------------------
        // ReadConf: read one graph, check conditions (1)-(7), return true on
        // EOF, false on success.
        // ------------------------------------------------------------------
        private static bool ReadConf(TextReader fp)
        {
            string name;
            while (true)
            {
                name = fp.ReadLine();
                if (name == null)
                    return true;
                int p = 0;
                while (p < name.Length && (name[p] == ' ' || name[p] == '\t'))
                    p++;
                if (p < name.Length && name[p] != '\r' && name[p] != '\n')
                    break;
            }
            lastName = name.Trim();

            // line 2: verts, ringsize, #extendable colourings, max cons subset
            string s = fp.ReadLine();
            if (s == null)
            {
                Die(11, "Error on line 2 while reading " + lastName);
                return true;
            }
            int[] v = ParseInts(s);
            if (v.Length < 4)
                Die(11, "Error on line 2 while reading " + lastName);
            graph[0, 0] = v[0];
            graph[0, 1] = v[1];
            graph[0, 2] = v[2];
            graph[0, 3] = v[3];

            int n = graph[0, 0];
            int r = graph[0, 1];
            if (n >= VERTS)
                Die(17, lastName + " has more than " + (VERTS - 1) + " vertices");

            // line 3: the contraction, "0" or "k u1 v1 ... uk vk"
            s = fp.ReadLine();
            if (s == null)
                Die(13, "Error on line 3 while reading " + lastName);
            int[] cvals = ParseInts(s);
            int items = Math.Min(cvals.Length, 9);
            for (int k = 0; k < items; k++)
                graph[0, 4 + k] = cvals[k];
            if (2 * graph[0, 4] + 1 != items)
                Die(13, "Error on line 3 while reading " + lastName);

            // adjacency lists
            for (int row = 1; row <= n; row++)
            {
                s = fp.ReadLine();
                if (s == null)
                    Die(14, "Error while reading vertex " + row + " of " + lastName);
                int[] nums = ParseInts(s);
                if (nums.Length < 2 || nums[0] != row)
                    Die(14, "Error while reading vertex " + row + " of " + lastName);
                graph[row, 0] = nums[1];
                if (graph[row, 0] >= DEG)
                    Die(14, "Vertex degree larger than " + (DEG - 1) + " in " + lastName);
                if (nums.Length < 2 + graph[row, 0])
                    Die(15, "Error while reading neighbour of " + row + " of " + lastName);
                for (int j = 1; j <= graph[row, 0]; j++)
                    graph[row, j] = nums[j + 1];
            }

            // coordinates: eight integers per line, last line may be short
            int idx = 1;
            while (idx <= n)
            {
                s = fp.ReadLine();
                if (s == null)
                    Die(17, "Error while reading coordinates of " + lastName);
                int[] nums = ParseInts(s);
                if (nums.Length == 0)
                    Die(17, "Error while reading coordinates of " + lastName);
                idx += Math.Min(nums.Length, 8);
            }

            // blank separator line
            s = fp.ReadLine();
            if (s == null || s.TrimStart(' ', '\t').Length != 0)
                Die(18, "No blank line following configuration " + lastName);

            // condition (1)
            if (r < 2 || n <= r)
                ReadErr(1);
            // condition (2)
            for (int i = 1; i <= r; i++)
                if (graph[i, 0] < 3 || graph[i, 0] >= n)
                    ReadErr(2);
            for (int i = r + 1; i <= n; i++)
                if (graph[i, 0] < 5 || graph[i, 0] >= n)
                    ReadErr(2);
            // condition (3)
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= graph[i, 0]; j++)
                    if (graph[i, j] < 1 || graph[i, j] > n)
                        ReadErr(3);
            // condition (4)
            for (int i = 1; i <= r; i++)
            {
                if (graph[i, 1] != (i == r ? 1 : i + 1))
                    ReadErr(4);
                if (graph[i, graph[i, 0]] != (i == 1 ? r : i - 1))
                    ReadErr(4);
                for (int j = 2; j < graph[i, 0]; j++)
                    if (graph[i, j] <= r || graph[i, j] > n)
                        ReadErr(4);
            }
            // condition (5)
            int k2 = 0;
            for (int i = 1; i <= n; i++)
                k2 += graph[i, 0];
            if (k2 != 6 * (n - 1) - 2 * r)
                ReadErr(5);
            // condition (6)
            for (int i = r + 1; i <= n; i++)
            {
                int k = 0;
                int d = graph[i, 0];
                for (int j = 1; j <= d; j++)
                {
                    int next = j < d ? j + 1 : 1;
                    if (graph[i, j] > r && graph[i, next] <= r)
                    {
                        k++;
                        int next2 = j < d - 1 ? j + 2 : j + 2 - d;
                        if (graph[i, next2] <= r)
                            k++;
                    }
                }
                if (k > 2)
                    ReadErr(6);
            }
            // condition (7)
            for (int i = 1; i <= n; i++)
            {
                for (int j = 1; j <= graph[i, 0]; j++)
                {
                    int a;
                    if (j == graph[i, 0])
                    {
                        if (i <= r)
                            continue;
                        a = graph[i, 1];
                    }
                    else
                    {
                        a = graph[i, j + 1];
                    }
                    int k = graph[i, j];
                    int p;
                    for (p = 1; p < graph[k, 0]; p++)
                        if (a == graph[k, p] && i == graph[k, p + 1])
                            break;
                    if (p == graph[k, 0] && (a != graph[k, p] || i != graph[k, 1]))
                        ReadErr(7);
                }
            }
            return false;
        }

        private static void ReadErr(int n)
        {
            Die(57, "Error " + n.ToString(CultureInfo.InvariantCulture) +
                    " while reading configuration " + lastName);
        }

        private static int[] ParseInts(string s)
        {
            var result = new List<int>();
            int i = 0;
            while (i < s.Length)
            {
                while (i < s.Length && !char.IsDigit(s[i]) && s[i] != '-' && s[i] != '+')
                    i++;
                if (i >= s.Length)
                    break;
                int sign = 1;
                if (s[i] == '-')
                {
                    sign = -1;
                    i++;
                }
                else if (s[i] == '+')
                {
                    i++;
                }
                if (i >= s.Length || !char.IsDigit(s[i]))
                {
                    i++;
                    continue;
                }
                int value = 0;
                while (i < s.Length && char.IsDigit(s[i]))
                {
                    value = value * 10 + (s[i] - '0');
                    i++;
                }
                result.Add(sign * value);
            }
            return result.ToArray();
        }

        // ------------------------------------------------------------------
        // strip / ininterval: number the edges, ring edges first.
        // ------------------------------------------------------------------
        private static void Strip()
        {
            for (int u = 1; u < VERTS; u++)
                for (int v = 1; v < VERTS; v++)
                    edgeno[u, v] = 0;

            int verts = graph[0, 0];
            int ring = graph[0, 1];
            for (int v = 1; v <= ring; v++)
            {
                int u = v > 1 ? v - 1 : ring;
                edgeno[u, v] = v;
                edgeno[v, u] = v;
            }

            var done = new int[VERTS];
            var max = new int[VERTS];
            for (int v = 1; v <= verts; v++)
                done[v] = 0;

            int term = 3 * (verts - 1) - ring;

            for (int x = ring + 1; x <= verts; x++)
            {
                int maxint = 0, maxes = 0;
                for (int v = ring + 1; v <= verts; v++)
                {
                    if (done[v] != 0)
                        continue;
                    int inter = InInterval(v, done);
                    if (inter > maxint)
                    {
                        maxint = inter;
                        maxes = 1;
                        max[1] = v;
                    }
                    else if (inter == maxint)
                    {
                        max[++maxes] = v;
                    }
                }

                int maxdeg = 0, best = 0;
                for (int h = 1; h <= maxes; h++)
                {
                    int d = graph[max[h], 0];
                    if (d > maxdeg)
                    {
                        maxdeg = d;
                        best = max[h];
                    }
                }

                int dBest = graph[best, 0];
                int first = 1;
                int previous = done[graph[best, dBest]];
                while (previous != 0 || done[graph[best, first]] == 0)
                {
                    previous = done[graph[best, first++]];
                    if (first > dBest)
                    {
                        first = 1;
                        break;
                    }
                }

                int h2 = first;
                while (done[graph[best, h2]] != 0)
                {
                    int w = graph[best, h2];
                    edgeno[best, w] = term;
                    edgeno[w, best] = term;
                    term--;
                    if (h2 == dBest)
                    {
                        if (first == 1)
                            break;
                        h2 = 0;
                    }
                    h2++;
                }
                done[best] = 1;
            }

            for (int x = 1; x <= ring; x++)
            {
                int maxint = 0;
                int best = 0;
                for (int v = 1; v <= ring; v++)
                {
                    if (done[v] != 0)
                        continue;
                    int u = v > 1 ? v - 1 : ring;
                    int w = v < ring ? v + 1 : 1;
                    int inter = 3 * graph[v, 0] + 4 * (done[u] + done[w]);
                    if (inter > maxint)
                    {
                        maxint = inter;
                        best = v;
                    }
                }

                int d = graph[best, 0];
                int uBest = best > 1 ? best - 1 : ring;
                if (done[uBest] != 0)
                {
                    for (int h = d - 1; h >= 2; h--)
                    {
                        int w = graph[best, h];
                        edgeno[best, w] = term;
                        edgeno[w, best] = term;
                        term--;
                    }
                }
                else
                {
                    for (int h = 2; h < d; h++)
                    {
                        int w = graph[best, h];
                        edgeno[best, w] = term;
                        edgeno[w, best] = term;
                        term--;
                    }
                }
                done[best] = 1;
            }
        }

        private static int InInterval(int v, int[] done)
        {
            int d = graph[v, 0];
            int first = 1;
            while (first < d && done[graph[v, first]] == 0)
                first++;
            if (first == d)
                return done[graph[v, d]];

            int last = first;
            while (last < d && done[graph[v, last + 1]] != 0)
                last++;
            int length = last - first + 1;
            if (last == d)
                return length;

            if (first > 1)
            {
                for (int j = last + 2; j <= d; j++)
                    if (done[graph[v, j]] != 0)
                        return 0;
                return length;
            }

            int worried = 0;
            for (int j = last + 2; j <= d; j++)
            {
                if (done[graph[v, j]] != 0)
                {
                    length++;
                    worried = 1;
                }
                else if (worried != 0)
                {
                    return 0;
                }
            }
            return length;
        }

        // ------------------------------------------------------------------
        // findangles: build angle/diffangle/sameangle and verify the
        // contraction (sparse, and a triad when |X| = 4).
        // ------------------------------------------------------------------
        private static void FindAngles()
        {
            int verts = graph[0, 0];
            int ring = graph[0, 1];
            int edges = 3 * verts - 3 - ring;
            if (edges >= EDGES)
                Die(20, "Configuration has more than " + (EDGES - 1) + " edges");

            Strip();

            for (int i = 0; i < EDGES + 1; i++)
                contract[i] = 0;
            contract[0] = graph[0, 4];
            if (contract[0] < 0 || contract[0] > 4)
                Die(27, "         ***  ERROR: INVALID CONTRACT  ***\n");

            for (int i = 5; i <= 2 * contract[0] + 4; i++)
                if (graph[0, i] < 1 || graph[0, i] > verts)
                    Die(29, "         ***  ERROR: ILLEGAL CONTRACT  ***\n");

            contract[EDGES] = graph[0, 3];
            for (int i = 1; i <= contract[0]; i++)
            {
                int u = graph[0, 2 * i + 3];
                int v = graph[0, 2 * i + 4];
                if (edgeno[u, v] < 1)
                    Die(29, "         ***  ERROR: CONTRACT CONTAINS NON-EDGE  ***\n");
                contract[edgeno[u, v]] = 1;
            }
            for (int i = 1; i <= ring; i++)
                if (contract[i] != 0)
                    Die(21, "         ***  ERROR: CONTRACT IS NOT SPARSE  ***\n");

            for (int i = 1; i <= edges; i++)
                diffangle[i, 0] = sameangle[i, 0] = angle[i, 0] = 0;
            diffangle[0, 0] = angle[0, 0] = verts;
            diffangle[0, 1] = angle[0, 1] = ring;
            diffangle[0, 2] = angle[0, 2] = edges;

            for (int v = 1; v <= verts; v++)
            {
                for (int h = 1; h <= graph[v, 0]; h++)
                {
                    if (v <= ring && h == graph[v, 0])
                        continue;
                    int i = h < graph[v, 0] ? h + 1 : 1;
                    int u = graph[v, h];
                    int w = graph[v, i];
                    int a = edgeno[v, w];
                    int b = edgeno[u, w];
                    int c = edgeno[u, v];
                    if (contract[a] != 0 && contract[b] != 0)
                        Die(22, "         ***  ERROR: CONTRACT IS NOT SPARSE  ***\n");

                    if (a > c)
                    {
                        angle[c, ++angle[c, 0]] = a;
                        if (contract[a] == 0 && contract[b] == 0 && contract[c] == 0)
                            diffangle[c, ++diffangle[c, 0]] = a;
                        if (contract[b] != 0)
                            sameangle[c, ++sameangle[c, 0]] = a;
                    }
                    if (b > c)
                    {
                        angle[c, ++angle[c, 0]] = b;
                        if (contract[a] == 0 && contract[b] == 0 && contract[c] == 0)
                            diffangle[c, ++diffangle[c, 0]] = b;
                        if (contract[a] != 0)
                            sameangle[c, ++sameangle[c, 0]] = b;
                    }
                }
            }

            if (contract[0] < 4)
                return;

            for (int v = ring + 1; v <= verts; v++)
            {
                int a = 0;
                for (int i = 1; i <= graph[v, 0]; i++)
                {
                    int u = graph[v, i];
                    for (int j = 5; j <= 12; j++)
                        if (u == graph[0, j])
                        {
                            a++;
                            break;
                        }
                }
                if (a < 3)
                    continue;
                if (graph[v, 0] >= 6)
                    return;

                for (int u = 0; u <= verts; u++)
                    neighbour[u] = 0;
                for (int i = 1; i <= graph[v, 0]; i++)
                    neighbour[graph[v, i]] = 1;
                for (int j = 5; j <= 12; j++)
                    if (neighbour[graph[0, j]] == 0)
                        return;
            }
            Die(28, "         ***  ERROR: CONTRACT HAS NO TRIAD  ***\n");
        }

        // ------------------------------------------------------------------
        // findlive: compute C_0, the ring colourings that do NOT extend to a
        // tricolouring of the free completion.
        // ------------------------------------------------------------------
        private static int FindLive(int ncodes)
        {
            int ring = angle[0, 1];
            int edges = angle[0, 2];
            int bigno = (power[ring + 1] - 1) / 2;

            liveC[edges] = 1;
            int j = edges - 1;
            liveC[j] = 2;
            forbiddenLive[j] = 5;
            int extent = 0;

            while (true)
            {
                while ((forbiddenLive[j] & liveC[j]) != 0)
                {
                    liveC[j] <<= 1;
                    while ((liveC[j] & 8) != 0)
                    {
                        if (j >= edges - 1)
                        {
                            PrintStatus(ring, ncodes, extent, graph[0, 2]);
                            return ncodes - extent;
                        }
                        liveC[++j] <<= 1;
                    }
                }

                if (j == ring + 1)
                {
                    Record(liveC, ring, bigno, ref extent);
                    liveC[j] <<= 1;
                    while ((liveC[j] & 8) != 0)
                    {
                        if (j >= edges - 1)
                        {
                            PrintStatus(ring, ncodes, extent, graph[0, 2]);
                            return ncodes - extent;
                        }
                        liveC[++j] <<= 1;
                    }
                }
                else
                {
                    int aj = --j;
                    liveC[j] = 1;
                    int u = 0;
                    for (int i = 1; i <= angle[aj, 0]; i++)
                        u |= liveC[angle[aj, i]];
                    forbiddenLive[j] = u;
                }
            }
        }

        private static void Record(int[] col, int ring, int bigno, ref int extent)
        {
            for (int i = 1; i < 5; i++)
                weight5[i] = 0;
            for (int i = 1; i <= ring; i++)
            {
                int value = 7 - col[angle[i, 1]] - col[angle[i, 2]];
                weight5[value] += power[i];
            }
            int min = weight5[4], max = weight5[4];
            for (int i = 1; i <= 2; i++)
            {
                int w = weight5[i];
                if (w < min)
                    min = w;
                else if (w > max)
                    max = w;
            }
            int colno = bigno - 2 * min - max;
            if (live[colno] != 0)
            {
                extent++;
                live[colno] = 0;
            }
        }

        private static int InLive(int[] col, int ring, int bigno)
        {
            for (int i = 1; i < 5; i++)
                weight5[i] = 0;
            for (int i = 1; i <= ring; i++)
                weight5[col[i]] += power[i];
            int min = weight5[4], max = weight5[4];
            for (int i = 1; i <= 2; i++)
            {
                int w = weight5[i];
                if (w < min)
                    min = w;
                else if (w > max)
                    max = w;
            }
            int colno = bigno - 2 * min - max;
            return live[colno];
        }

        private static void PrintStatus(int ring, int totalcols, int extent, int extentclaim)
        {
            var sb = new StringBuilder();
            sb.Append("\n\n   This has ring-size ")
              .Append(ring.ToString(CultureInfo.InvariantCulture))
              .Append(", so there are ")
              .Append(totalcols.ToString(CultureInfo.InvariantCulture))
              .Append(" colourings total,\n   and ")
              .Append(SimatchNumber[ring].ToString(CultureInfo.InvariantCulture))
              .Append(" balanced signed matchings.\n");
            sb.Append("\n   There are ")
              .Append(extent.ToString(CultureInfo.InvariantCulture))
              .Append(" colourings that extend to the configuration.");
            if (extent != extentclaim)
                Die(31, "\n   *** ERROR: DISCREPANCY IN NUMBER OF EXTENDING COLOURINGS ***\n");
            sb.Append("\n\n            remaining               remaining balanced\n");
            sb.Append("           colourings               signed matchings\n");
            sb.Append("\n              ")
              .Append((totalcols - extent).ToString(CultureInfo.InvariantCulture).PadLeft(7));
            Out.Write(sb.ToString());
        }

        // ------------------------------------------------------------------
        // testmatch / augment / checkreality / stillreal: enumerate balanced
        // signed matchings and repeatedly refine the "real" bitmap.
        // ------------------------------------------------------------------
        private static void TestMatch(int ring, int nchar)
        {
            int nreal = 0;
            byte bit = 1;
            int realterm = 0;

            for (int a = 2; a <= ring; a++)
                for (int b = 1; b < a; b++)
                {
                    int[] mw = matchweight[a][b];
                    mw[0] = 2 * (power[a] + power[b]);
                    mw[1] = 2 * (power[a] - power[b]);
                    mw[2] = power[a] + power[b];
                    mw[3] = power[a] - power[b];
                }

            for (int a = 2; a < ring; a++)
                for (int b = 1; b < a; b++)
                {
                    int n = 0;
                    weight[1] = matchweight[a][b];
                    if (b >= 3)
                    {
                        n = 1;
                        interval[1] = 1;
                        interval[2] = b - 1;
                    }
                    if (a >= b + 3)
                    {
                        n++;
                        interval[2 * n - 1] = b + 1;
                        interval[2 * n] = a - 1;
                    }
                    Augment(n, interval, 1, ref nreal, ring, 0, 0,
                            ref bit, ref realterm, nchar);
                }

            for (int a = 2; a <= ring; a++)
                for (int b = 1; b < a; b++)
                {
                    int[] mw = matchweight[a][b];
                    mw[0] = power[a] + power[b];
                    mw[1] = power[a] - power[b];
                    mw[2] = -power[a] - power[b];
                    mw[3] = -power[a] - 2 * power[b];
                }

            for (int b = 1; b < ring; b++)
            {
                int n = 0;
                weight[1] = matchweight[ring][b];
                if (b >= 3)
                {
                    n = 1;
                    interval[1] = 1;
                    interval[2] = b - 1;
                }
                if (ring >= b + 3)
                {
                    n++;
                    interval[2 * n - 1] = b + 1;
                    interval[2 * n] = ring - 1;
                }
                Augment(n, interval, 1, ref nreal, ring, (power[ring + 1] - 1) / 2, 1,
                        ref bit, ref realterm, nchar);
            }

            Out.WriteLine("               " + nreal.ToString(CultureInfo.InvariantCulture));
        }

        private static void Augment(int n, int[] interval, int depth, ref int nreal,
                                    int ring, int basecol, int on,
                                    ref byte bit, ref int realterm, int nchar)
        {
            CheckReality(depth, ref nreal, ring, basecol, on,
                         ref bit, ref realterm, nchar);
            depth++;
            int[] newinterval = newIntervals[depth];

            for (int r = 1; r <= n; r++)
            {
                int lower = interval[2 * r - 1];
                int upper = interval[2 * r];
                for (int i = lower + 1; i <= upper; i++)
                    for (int j = lower; j < i; j++)
                    {
                        weight[depth] = matchweight[i][j];
                        // C leaves h at 2*r-1 after this loop; the value is
                        // reused as the insert position below.
                        int h = 1;
                        for (; h < 2 * r - 1; h++)
                            newinterval[h] = interval[h];
                        int newn = r - 1;
                        if (j > lower + 1)
                        {
                            newn++;
                            newinterval[h++] = lower;
                            newinterval[h++] = j - 1;
                        }
                        if (i > j + 1)
                        {
                            newn++;
                            newinterval[h++] = j + 1;
                            newinterval[h++] = i - 1;
                        }
                        Augment(newn, newinterval, depth, ref nreal, ring, basecol, on,
                                ref bit, ref realterm, nchar);
                    }
            }
        }

        private static void CheckReality(int depth, ref int nreal, int ring,
                                         int basecol, int on,
                                         ref byte bit, ref int realterm, int nchar)
        {
            int nbits = 1 << (depth - 1);
            for (int k = 0; k < nbits; k++, bit = (byte)(bit << 1))
            {
                if (bit == 0)
                {
                    bit = 1;
                    realterm++;
                    if (realterm > nchar)
                        Die(32, "More than " + nchar.ToString(CultureInfo.InvariantCulture) +
                                " entries in real are needed");
                }
                if ((bit & real[realterm]) == 0)
                    continue;

                int col = basecol;
                int parity = ring & 1;
                int left = k;
                for (int i = 1; i < depth; i++, left >>= 1)
                {
                    if ((left & 1) != 0)
                    {
                        parity ^= 1;
                        choice[i] = weight[i][1];
                        col += weight[i][3];
                    }
                    else
                    {
                        choice[i] = weight[i][0];
                        col += weight[i][2];
                    }
                }
                if (parity != 0)
                {
                    choice[depth] = weight[depth][1];
                    col += weight[depth][3];
                }
                else
                {
                    choice[depth] = weight[depth][0];
                    col += weight[depth][2];
                }

                bool ok = StillReal(col, depth, on);
                if (!ok)
                    real[realterm] = (byte)(real[realterm] ^ bit);
                else
                    nreal++;
            }
        }

        private static bool StillReal(int col, int depth, int on)
        {
            ntwisted = 0;
            nuntwisted = 0;
            if (col < 0)
            {
                if (live[-col] == 0)
                    return false;
                twisted[ntwisted++] = -col;
                sum[0] = col;
            }
            else
            {
                if (live[col] == 0)
                    return false;
                untwisted[nuntwisted++] = sum[0] = col;
            }

            int mark = 1;
            for (int i = 2, twopower = 1; i <= depth; i++, twopower <<= 1)
            {
                int c = choice[i];
                for (int j = 0; j < twopower; j++, mark++)
                {
                    int b = sum[j] - c;
                    if (b < 0)
                    {
                        if (live[-b] == 0)
                            return false;
                        twisted[ntwisted++] = -b;
                        sum[mark] = b;
                    }
                    else
                    {
                        if (live[b] == 0)
                            return false;
                        untwisted[nuntwisted++] = sum[mark] = b;
                    }
                }
            }

            if (on != 0)
            {
                for (int i = 0; i < ntwisted; i++)
                    live[twisted[i]] = (byte)(live[twisted[i]] | 8);
                for (int i = 0; i < nuntwisted; i++)
                    live[untwisted[i]] = (byte)(live[untwisted[i]] | 4);
            }
            else
            {
                for (int i = 0; i < ntwisted; i++)
                    live[twisted[i]] = (byte)(live[twisted[i]] | 2);
                for (int i = 0; i < nuntwisted; i++)
                    live[untwisted[i]] = (byte)(live[untwisted[i]] | 2);
            }
            return true;
        }

        private static int UpdateLive(int ncols, ref int nlive)
        {
            int oldnlive = nlive;
            int newnlive = 0;
            if (live[0] > 1)
                live[0] = 15;
            for (int i = 0; i < ncols; i++)
            {
                if (live[i] != 15)
                    live[i] = 0;
                else
                {
                    newnlive++;
                    live[i] = 1;
                }
            }
            nlive = newnlive;
            Out.Write("            " + newnlive.ToString(CultureInfo.InvariantCulture).PadLeft(9));

            if (newnlive < oldnlive && newnlive > 0)
                return 1;
            if (newnlive == 0)
                Out.Write("\n\n\n                  ***  D-reducible  ***\n\n");
            else
                Out.Write("\n\n\n                ***  Not D-reducible  ***\n");
            return 0;
        }

        // ------------------------------------------------------------------
        // checkcontract: verify that the claimed contraction really is one.
        // ------------------------------------------------------------------
        private static void CheckContract(int nlive)
        {
            if (nlive == 0)
            {
                if (contract[0] == 0)
                {
                    Out.Write("\n");
                    return;
                }
                Die(23, "         ***  ERROR: CONTRACT PROPOSED  ***\n");
            }
            if (contract[0] == 0)
                Die(24, "       ***  ERROR: NO CONTRACT PROPOSED  ***\n");
            if (nlive != contract[EDGES])
                Die(25, "       ***  ERROR: DISCREPANCY IN EXTERIOR SIZE  ***\n");

            int ring = diffangle[0, 1];
            int bigno = (power[ring + 1] - 1) / 2;
            int start = diffangle[0, 2];
            while (contract[start] != 0)
                start--;

            contractC[start] = 1;
            int j = start;
            while (contract[--j] != 0)
            {
            }
            int dmCount = diffangle[j, 0];
            int smCount = sameangle[j, 0];
            contractC[j] = 1;
            int u = 4;
            for (int i = 1; i <= dmCount; i++)
                u |= contractC[diffangle[j, i]];
            for (int i = 1; i <= smCount; i++)
                u |= ~contractC[sameangle[j, i]];
            forbiddenContract[j] = u;

            while (true)
            {
                while ((forbiddenContract[j] & contractC[j]) != 0)
                {
                    contractC[j] <<= 1;
                    while ((contractC[j] & 8) != 0)
                    {
                        while (contract[++j] != 0)
                        {
                        }
                        if (j >= start)
                        {
                            Out.Write("               ***  Contract confirmed  ***\n\n");
                            return;
                        }
                        contractC[j] <<= 1;
                    }
                }

                if (j == 1)
                {
                    if (InLive(contractC, ring, bigno) != 0)
                        Die(26, "       ***  ERROR: INPUT CONTRACT IS INCORRECT  ***\n");
                    contractC[j] <<= 1;
                    while ((contractC[j] & 8) != 0)
                    {
                        while (contract[++j] != 0)
                        {
                        }
                        if (j >= start)
                        {
                            Out.Write("               ***  Contract confirmed  ***\n\n");
                            return;
                        }
                        contractC[j] <<= 1;
                    }
                    continue;
                }

                while (contract[--j] != 0)
                {
                }
                dmCount = diffangle[j, 0];
                smCount = sameangle[j, 0];
                contractC[j] = 1;
                u = 0;
                for (int i = 1; i <= dmCount; i++)
                    u |= contractC[diffangle[j, i]];
                for (int i = 1; i <= smCount; i++)
                    u |= ~contractC[sameangle[j, i]];
                forbiddenContract[j] = u;
            }
        }
    }
}
