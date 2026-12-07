using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FourColorReducer
{
    /// <summary>
    /// Faithful C# translation of discharge.c (Robertson, Sanders, Seymour,
    /// Thomas, version 1, 24 May 1995, modified 14 January 1997).  It reads
    /// the 32 discharging rules, derives the outlets, reads the 633 reducible
    /// configurations, and checks a presentation file (present7 ... present11)
    /// line by line, ending with "xxx verified."
    /// </summary>
    internal static class Discharger
    {
        private const int VERTS = 27;
        private const int DEG = 13;
        private const int CONFS = 640;
        private const int MAXVAL = 12;
        private const int CARTVERT = 5 * MAXVAL + 2;
        private const int INFTY = 12;
        private const int MAXOUTLETS = 110;
        private const int MAXSTR = 256;
        private const int MAXSYM = 50;
        private const int MAXELIST = 134;
        private const int MAXASTACK = 5;
        private const int MAXLEV = 12;

        private const int PRTALL = 4;
        private const int PRTPAI = 3;
        private const int PRTBAS = 2;
        private const int PRTLIN = 1;

        private const string RULEFILE = "rules";
        private const string UNAVSET = "unavoidable.conf";
        private const string OUTLETFILE = "outlet.et";

        public static TextWriter Out = Console.Out;

        // -------- data types --------
        private sealed class Axle
        {
            public readonly int[] low = new int[CARTVERT];
            public readonly int[] upp = new int[CARTVERT];

            public void CopyFrom(Axle b)
            {
                int deg5 = 5 * b.upp[0];
                for (int j = 0; j <= deg5; j++)
                {
                    low[j] = b.low[j];
                    upp[j] = b.upp[j];
                }
            }
        }

        private sealed class Outlet
        {
            public int number;
            public int nolines;
            public int value;
            public readonly int[] pos = new int[17];
            public readonly int[] low = new int[17];
            public readonly int[] upp = new int[17];
        }

        private struct Cond
        {
            public int n, m;
        }

        private sealed class PosOut
        {
            public Outlet T;
            public int x;
        }

        private struct Query
        {
            public int u, v, z, xi;
        }

        // -------- static state --------
        private static readonly Axle[] axles = new Axle[MAXLEV + 1];
        private static readonly Outlet[] sym = new Outlet[MAXSYM + 1];
        private static readonly Outlet[] outlet = new Outlet[MAXOUTLETS];
        private static readonly PosOut[] posout = new PosOut[2 * MAXOUTLETS];
        private static readonly Cond[] cond = new Cond[MAXLEV + 1];
        private static readonly Axle[] astack = new Axle[MAXASTACK];
        private static Axle bAxle;
        private static int nouts;

        private static readonly int[][,] conf = new int[CONFS][,];
        private static readonly Query[][] redquestions = new Query[CONFS][];
        private static int noconf;

        private static readonly int[,,] edgelist = new int[12, 9, MAXELIST];
        private static readonly int[,] adjmatReduce = new int[CARTVERT, CARTVERT];
        private static readonly int[,] adjmatOutlet = new int[CARTVERT, CARTVERT];
        private static readonly int[,] adjmatIso = new int[CARTVERT, CARTVERT];
        private static readonly int[,] xIso = new int[CARTVERT, CARTVERT];
        private static readonly int[] image = new int[CARTVERT];
        private static readonly int[] reached = new int[CARTVERT];
        private static readonly int[] usedIso = new int[CARTVERT];
        private static readonly int[] usedRooted = new int[CARTVERT];

        private static StreamReader presentation;
        private static int lineCounter;

        static Discharger()
        {
            for (int i = 0; i < axles.Length; i++) axles[i] = new Axle();
            for (int i = 0; i < sym.Length; i++) sym[i] = new Outlet();
            for (int i = 0; i < outlet.Length; i++) outlet[i] = new Outlet();
            for (int i = 0; i < posout.Length; i++) posout[i] = new PosOut();
            for (int i = 0; i < astack.Length; i++) astack[i] = new Axle();
            bAxle = new Axle();
            for (int i = 0; i < redquestions.Length; i++)
                redquestions[i] = new Query[VERTS];
        }

        private static void Die(int code, string message)
        {
            throw new FatalException(code, message, true);
        }

        private static void Error(string message, int lineno)
        {
            throw new FatalException(lineno, message + " on line " +
                                     lineno.ToString(CultureInfo.InvariantCulture), true);
        }

        private static void ErrorWithPrefix(string prefix, string message, int lineno)
        {
            throw new FatalException(lineno, prefix + message + " on line " +
                                     lineno.ToString(CultureInfo.InvariantCulture), true);
        }

        private static void DieSilent(int code)
        {
            throw new FatalException(code, "", false, true);
        }

        // -------- main --------
        public static int Run(string[] args)
        {
            int prtline = 0, printmode = 0;
            string fname = "present7";
            if (args.Length > 0)
                fname = args[0];
            if (args.Length >= 3)
            {
                prtline = int.Parse(args[1], CultureInfo.InvariantCulture);
                printmode = int.Parse(args[2], CultureInfo.InvariantCulture);
            }

            OpenPresentation(fname);
            Out.WriteLine("Verifying " + fname);
            Out.Flush();
            int print = prtline == 0 ? printmode : 0;

            int lineno = GetString();
            if (print >= PRTLIN)
                PrintLine(lineno, currentLine);

            int deg = 0;
            List<int> degNums = ParseInts(currentLine);
            if (degNums.Count > 0)
                deg = degNums[0];
            if (deg < 5 || deg > MAXVAL)
                Error("Invalid degree", lineno);

            if (print >= PRTBAS)
                Out.WriteLine("Allocating " + ((MAXLEV + 1) * 2 * CARTVERT * 4).ToString(CultureInfo.InvariantCulture) +
                              " bytes for axles, " + ((MAXSYM + 1) * ((3 + 3 * 17) * 4)).ToString(CultureInfo.InvariantCulture) +
                              " bytes for sym");

            axles[0].low[0] = axles[0].upp[0] = deg;
            for (int i = 1; i <= 5 * deg; i++)
            {
                axles[0].low[i] = 5;
                axles[0].upp[i] = INFTY;
            }

            CheckHubcap(axles[0], null, 0, print);  // read rules, compute outlets
            ReduceInit();                            // read unavoidable set

            int lev = 0, nosym = 0;
            while (lev >= 0)
            {
                if (lev >= MAXLEV)
                    Error("More than " + MAXLEV.ToString(CultureInfo.InvariantCulture) + " levels", lineno);
                Axle A = axles[lev];
                if (lineno == prtline)
                    print = 0;
                lineno = GetString();
                if (lineno == prtline)
                    print = printmode;
                if (print >= PRTLIN)
                    PrintLine(lineno, currentLine);

                string line = currentLine.TrimStart(' ', '\t');
                int sp = line.IndexOf(' ');
                string rest = sp < 0 ? "" : line.Substring(sp + 1).TrimStart(' ', '\t');

                List<int> levelNums = ParseInts(line);
                int a = levelNums.Count > 0 ? levelNums[0] : -1;
                if (a != lev)
                    Die(6, "Level " + lev.ToString(CultureInfo.InvariantCulture) +
                           " expected on line " + lineno.ToString(CultureInfo.InvariantCulture));

                char ch = rest.Length > 0 ? rest[0] : '\0';
                switch (ch)
                {
                    case 'S':
                        CheckSymmetry(rest, A, nosym, lineno);
                        break;
                    case 'R':
                        if (ReduceTest(A, lineno, print >= PRTBAS ? 1 : 0) != 1)
                            Error("Reducibility failed", lineno);
                        break;
                    case 'H':
                        CheckHubcap(A, currentLine, lineno, print);
                        break;
                    case 'C':
                        CheckCondition(rest, A, ref nosym, lev, lineno, print);
                        lev++;
                        continue;
                    default:
                        Error("Invalid instruction", lineno);
                        break;
                }

                // delete symmetries whose scope ends at this level
                // The C code tests sym[nosym-1] even when nosym == 0; for this
                // input that stale read evaluates true, so the header is always
                // printed in basic print mode (the loop below is still guarded).
                if (print >= PRTBAS && (nosym == 0 || sym[nosym - 1].nolines - 1 >= lev))
                {
                    Out.Write("Deleting symetries:");
                    for (int i = nosym; i >= 1 && sym[i - 1].nolines - 1 >= lev; i--)
                        Out.Write(" " + sym[i - 1].number.ToString(CultureInfo.InvariantCulture));
                    Out.WriteLine();
                    Out.Flush();
                }
                while (nosym >= 1 && sym[nosym - 1].nolines - 1 >= lev)
                    nosym--;
                lev--;
            }

            lineno = GetString();
            string q = currentLine.TrimStart(' ', '\t');
            if (q.Length < 3 || q[0] != 'Q' || q[1] != '.' || q[2] != 'E')
                Error("`Q.E.D.' expected", lineno);
            Out.WriteLine(fname + " verified.");
            Out.Flush();
            return 0;
        }

        private static void OpenPresentation(string fname)
        {
            try
            {
                presentation = new StreamReader(fname);
            }
            catch (Exception)
            {
                Out.Flush();
                Die(3, "Unable to open file " + fname + " for reading");
            }
            lineCounter = 0;
        }

        private static string currentLine = "";

        private static int GetString()
        {
            lineCounter++;
            string line = presentation.ReadLine();
            if (line == null)
                Error("Unexpected end of input file", lineCounter);
            currentLine = line;
            return lineCounter;
        }

        private static void PrintLine(int lineno, string line)
        {
            Out.Write(lineno.ToString(CultureInfo.InvariantCulture).PadLeft(4) + ":" + line + "\n");
            Out.Flush();
        }

        private static List<int> ParseInts(string s)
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
                if (s[i] == '-') { sign = -1; i++; }
                else if (s[i] == '+') { i++; }
                if (i >= s.Length || !char.IsDigit(s[i])) { i++; continue; }
                int value = 0;
                while (i < s.Length && char.IsDigit(s[i]))
                {
                    value = value * 10 + (s[i] - '0');
                    i++;
                }
                result.Add(sign * value);
            }
            return result;
        }

        // -------- CheckCondition --------
        private static void CheckCondition(string s, Axle A, ref int pnosym, int lev, int lineno, int print)
        {
            int deg = A.low[0];
            List<int> nums = ParseInts(s);
            if (nums.Count < 2)
                Error("Syntax error", lineno);
            int n = nums[0], m = nums[1];

            if (n < 1 || n > 5 * deg)
                Error("Invalid vertex in condition", lineno);
            if (m < -8 || m > 9 || (m > -5 && m < 6))
                Error("Invalid condition", lineno);
            int j = (n - 1) / deg;
            int i = (n - 1) % deg + 1;
            if (n > 2 * deg && (A.low[i] != A.upp[i] || A.low[i] < j + 4))
                Error("Condition not compatible with A", lineno);

            axles[lev + 1].CopyFrom(A);
            if (m > 0)
            {
                if (A.low[n] >= m || m > A.upp[n])
                    Error("Invalid lower bound in condition", lineno);
                A.upp[n] = m - 1;
                axles[lev + 1].low[n] = m;
            }
            else
            {
                if (A.low[n] > -m || -m >= A.upp[n])
                    Error("Invalid upper bound in condition", lineno);
                A.low[n] = 1 - m;
                axles[lev + 1].upp[n] = -m;
            }

            bool good = true;
            for (i = 0; i <= lev; i++)
                if (cond[i].n > 2 * deg || cond[i].n < 1)
                    good = false;
            if (good)
            {
                if (pnosym >= MAXSYM)
                    Error("Too many symmetries", lineno);
                if (print >= PRTBAS)
                    Out.Write("Adding symmetry:");
                Outlet T = sym[pnosym++];
                T.number = lineno;
                T.value = 1;
                T.nolines = lev + 1;
                for (i = 0; i <= lev; ++i)
                {
                    T.pos[i] = cond[i].n;
                    if (cond[i].m > 0)
                    {
                        T.low[i] = cond[i].m;
                        T.upp[i] = INFTY;
                    }
                    else
                    {
                        T.low[i] = 5;
                        T.upp[i] = -cond[i].m;
                    }
                    if (print >= PRTBAS)
                        Out.Write(" (" + T.pos[i] + "," + T.low[i] + "," + T.upp[i] + ")");
                }
                if (print >= PRTBAS)
                {
                    Out.WriteLine();
                    Out.Flush();
                }
            }
            else if (print >= PRTBAS)
            {
                Out.WriteLine("Symmetry not added");
                Out.Flush();
            }

            cond[lev].n = n;
            cond[lev].m = m;
            cond[lev + 1].n = 0;
            cond[lev + 1].m = 0;
        }

        // -------- CheckSymmetry --------
        private static void CheckSymmetry(string s, Axle A, int nosym, int lineno)
        {
            List<int> nums = ParseInts(s);
            if (nums.Count < 4)
                Error("Syntax error", lineno);
            int k = nums[0], epsilon = nums[1], level = nums[2], line = nums[3];

            if (k < 0 || k > A.low[0] || epsilon < 0 || epsilon > 1)
                Error("Illegal symmetry", lineno);
            int i;
            for (i = 0; i < nosym; i++)
                if (sym[i].number == line)
                    break;
            if (i >= nosym)
                Error("No symmetry as requested", lineno);
            Outlet T = sym[i];
            if (T.nolines != level + 1)
                Error("Level mismatch", lineno);
            if (epsilon == 0)
            {
                if (OutletForced(A, T, k + 1) != 1)
                    Error("Invalid symmetry", lineno);
            }
            else
            {
                if (ReflForced(A, T, k + 1) != 1)
                    Error("Invalid reflected symmetry", lineno);
            }
        }

        // -------- CheckHubcap --------
        private static void CheckHubcap(Axle A, string str, int lineno, int print)
        {
            if (str == null)
            {
                nouts = ReadOutlets(A);
                for (int i = 0; i < nouts; i++)
                {
                    posout[i].T = outlet[i];
                    posout[i + nouts].T = outlet[i];
                }
                try
                {
                    using (var f = new StreamWriter(OUTLETFILE, false))
                    {
                        for (int i = 0; i < nouts; i++)
                            PrintOutlet(f, i, outlet[i]);
                    }
                    Out.WriteLine("Outlets written into file `" + OUTLETFILE + "'.");
                    Out.Flush();
                }
                catch (Exception)
                {
                    // C silently skips the message if fopen fails.
                }
                return;
            }

            int deg = A.low[0];
            var triples = new List<int[]>();
            var rx = new System.Text.RegularExpressions.Regex(@"\(\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*\)");
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(str))
            {
                triples.Add(new[]
                {
                    int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                });
            }
            int count = triples.Count;
            if (count > MAXVAL)
                Error("Too many hubcap elements", lineno);
            var x = new int[MAXVAL + 2];
            var y = new int[MAXVAL + 2];
            var v = new int[MAXVAL + 2];
            for (int i = 1; i <= count; i++)
            {
                x[i] = triples[i - 1][0];
                y[i] = triples[i - 1][1];
                v[i] = triples[i - 1][2];
            }
            // C: the loop index ends at number-of-members + 1, then x[0]=i-1.
            x[0] = count;

            if (print >= PRTBAS)
            {
                Out.WriteLine("Testing hubcap for:");
                PrintAxle(A);
                Out.Write("Forced positioned outlets:");
                for (int i = 1; i <= deg; i++)
                {
                    int printed = 0;
                    for (int j = 0; j < nouts; j++)
                    {
                        if (OutletForced(A, outlet[j], i) != 0)
                        {
                            if (printed == 0)
                            {
                                Out.Write("\nEdge " + i.ToString(CultureInfo.InvariantCulture).PadLeft(2) + ": ");
                                printed = 1;
                            }
                            Out.Write(outlet[j].number.ToString(CultureInfo.InvariantCulture).PadLeft(2) + " ");
                        }
                    }
                }
                Out.WriteLine();
                Out.Flush();
            }

            int total = 0;
            var covered = new int[MAXVAL + 2];
            var aux = new int[MAXVAL + 2];
            for (int i = 1; i <= deg; i++)
                covered[i] = aux[i] = 0;
            for (int i = 1; i <= x[0]; i++)
            {
                if (x[i] < 1 || x[i] > deg || y[i] < 1 || y[i] > deg)
                {
                    Out.Flush();
                    ErrorWithPrefix("Invalid hubcap member (" + x[i] + "," + y[i] + "," + v[i] + ")",
                                    "", lineno);
                }
                if (x[i] == y[i])
                {
                    total += 2 * v[i];
                    if (covered[x[i]] != 0)
                        Error("Invalid double cover", lineno);
                    covered[x[i]] = -1;
                }
                else
                {
                    total += (aux[x[i]] = v[i]);
                    if (covered[x[i]] == -1 || covered[y[i]] == -1)
                        Error("Invalid double cover", lineno);
                    covered[x[i]] = covered[x[i]] == 0 ? y[i] : -1;
                    covered[y[i]] = covered[y[i]] == 0 ? x[i] : -1;
                }
            }
            for (int i = 1; i <= deg; i++)
            {
                if (covered[i] == 0)
                    Error("Invalid hubcap", lineno);
                if (covered[i] == -1)
                    continue;
                if (covered[covered[i]] != i)
                    Error("Invalid hubcap", lineno);
                total += aux[i];
            }

            if (print >= PRTBAS)
                Out.WriteLine("Total double cover cost is " + total.ToString(CultureInfo.InvariantCulture));
            if (total > 20 * (deg - 6) + 1)
            {
                Out.Flush();
                ErrorWithPrefix("Double cover has cost " + total.ToString(CultureInfo.InvariantCulture) + ". ",
                                "Hubcap does not satisfy (H2)", lineno);
            }

            var s = new int[2 * MAXOUTLETS + 1];
            for (int i = 1; i <= x[0]; i++)
            {
                if (print >= PRTPAI)
                    Out.WriteLine("\n-->Checking hubcap member (" + x[i] + "," + y[i] + "," + v[i] + ")");
                int j;
                for (j = 0; j < nouts; j++)
                {
                    posout[j].x = x[i];
                    s[j] = 0;
                }
                if (x[i] != y[i])
                    for (; j < 2 * nouts; j++)
                    {
                        posout[j].x = y[i];
                        s[j] = 0;
                    }
                s[j] = 99;
                CheckBound(A, s, v[i], 0, 0, lineno, print);
            }
            if (print >= PRTPAI)
            {
                Out.WriteLine();
                Out.Flush();
            }
        }

        // -------- CheckBound --------
        private static void CheckBound(Axle A, int[] s, int maxch, int pos, int depth, int lineno, int print)
        {
            int deg = A.low[0];
            int forcedch = 0, allowedch = 0;
            for (int i = 0; s[i] < 99; i++)
            {
                PosOut PO = posout[i];
                if (s[i] > 0)
                    forcedch += PO.T.value;
                if (s[i] != 0)
                    continue;
                if (OutletForced(A, PO.T, PO.x) != 0)
                {
                    s[i] = 1;
                    forcedch += PO.T.value;
                }
                else if (OutletPermitted(A, PO.T, PO.x) == 0)
                {
                    s[i] = -1;
                }
                else if (PO.T.value > 0)
                {
                    allowedch += PO.T.value;
                }
            }

            if (print >= PRTPAI)
            {
                Indent(depth, "POs: ");
                for (int i = 0; s[i] < 99; i++)
                {
                    if (s[i] < 0)
                        continue;
                    if (s[i] == 0)
                        Out.Write("?");
                    Out.Write(posout[i].T.number + "," + posout[i].x + " ");
                }
                Out.WriteLine();
            }

            if (forcedch + allowedch <= maxch)
            {
                if (print >= PRTPAI)
                    Indent(depth, "Inequality holds. Case done.\n");
                return;
            }
            if (forcedch > maxch)
            {
                if (ReduceTest(A, lineno, print >= PRTALL ? 1 : 0) != 1)
                    Error("Incorrect hubcap upper bound", lineno);
                if (print >= PRTPAI && print < PRTALL)
                    Indent(depth, "Reducible. Case done.\n");
                return;
            }

            int[] sprime = new int[2 * MAXOUTLETS + 1];
            Axle AA = new Axle();
            for (; s[pos] < 99; pos++)
            {
                PosOut PO = posout[pos];
                if (s[pos] != 0 || PO.T.value < 0)
                    continue;
                int x = PO.x;

                AA.CopyFrom(A);
                for (int i = 0; i < PO.T.nolines; ++i)
                {
                    int p = PO.T.pos[i];
                    p = x - 1 + (p - 1) % deg < deg ? p + x - 1 : p + x - 1 - deg;
                    if (PO.T.low[i] > AA.low[p])
                        AA.low[p] = PO.T.low[i];
                    if (PO.T.upp[i] < AA.upp[p])
                        AA.upp[p] = PO.T.upp[i];
                    if (AA.low[p] > AA.upp[p])
                        Error("Unexpected error 321", lineno);
                }

                bool good = true;
                for (int i = 0; i < pos; i++)
                {
                    if (s[i] == -1 && OutletForced(AA, posout[i].T, posout[i].x) != 0)
                    {
                        if (print >= PRTPAI)
                        {
                            Indent(depth, "Positioned outlet ");
                            Out.Write(PO.T.number + "," + x + " can't be forced, because it forces " +
                                      posout[i].T.number + "," + posout[i].x + "\n");
                        }
                        good = false;
                        break;
                    }
                }
                if (good)
                {
                    int i2 = 0;
                    while ((sprime[i2] = s[i2]) < 99) i2++;
                    sprime[pos] = 1;
                    if (print >= PRTPAI)
                    {
                        Indent(depth, "Starting recursion with ");
                        Out.Write(PO.T.number + "," + x + " forced\n");
                    }
                    CheckBound(AA, sprime, maxch, pos + 1, depth + 1, lineno, print);
                }

                if (print >= PRTPAI)
                {
                    Indent(depth, "Rejecting positioned outlet ");
                    Out.Write(PO.T.number + "," + x + ". ");
                }
                s[pos] = -1;
                allowedch -= PO.T.value;
                if (allowedch + forcedch <= maxch)
                {
                    if (print >= PRTPAI)
                        Out.Write("Inequality holds.\n");
                    return;
                }
                if (print >= PRTPAI)
                    Out.Write("\n");
            }
            Error("Unexpected error 101", lineno);
        }

        private static int OutletForced(Axle A, Outlet T, int x)
        {
            int deg = A.low[0];
            x--;
            for (int i = 0; i < T.nolines; ++i)
            {
                int p = T.pos[i];
                p = x + (p - 1) % deg < deg ? p + x : p + x - deg;
                if (T.low[i] > A.low[p] || T.upp[i] < A.upp[p])
                    return 0;
            }
            return T.value;
        }

        private static int OutletPermitted(Axle A, Outlet T, int x)
        {
            int deg = A.low[0];
            x--;
            for (int i = 0; i < T.nolines; ++i)
            {
                int p = T.pos[i];
                p = x + (p - 1) % deg < deg ? p + x : p + x - deg;
                if (T.low[i] > A.upp[p] || T.upp[i] < A.low[p])
                    return 0;
            }
            return T.value;
        }

        private static int ReflForced(Axle A, Outlet T, int x)
        {
            int deg = A.low[0];
            x--;
            for (int i = 0; i < T.nolines; ++i)
            {
                int p = T.pos[i];
                p = x + (p - 1) % deg < deg ? p + x : p + x - deg;
                if (p < 1 || p > 2 * deg)
                    return 0;
                int q;
                if (p <= deg)
                    q = deg - p + 1;
                else if (p < 2 * deg)
                    q = 3 * deg - p;
                else
                    q = 2 * deg;
                if (T.low[i] > A.low[q] || T.upp[i] < A.upp[q])
                    return 0;
            }
            return T.value;
        }

        private static void PrintOutlet(StreamWriter f, int n, Outlet T)
        {
            f.WriteLine(n.ToString(CultureInfo.InvariantCulture) + "  " +
                        T.value.ToString(CultureInfo.InvariantCulture) + "              " +
                        T.number.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < T.nolines; ++i)
                f.WriteLine(T.pos[i].ToString(CultureInfo.InvariantCulture).PadLeft(2) + "  " +
                            T.low[i].ToString(CultureInfo.InvariantCulture).PadLeft(2) + "  " +
                            T.upp[i].ToString(CultureInfo.InvariantCulture).PadLeft(2));
            f.WriteLine();
            f.Flush();
        }

        private static void PrintAxle(Axle A)
        {
            int deg = A.upp[0];
            var sb = new StringBuilder();
            for (int i = 1; i <= 5 * deg; ++i)
            {
                if (A.low[i] == 5 && A.upp[i] == INFTY)
                    continue;
                sb.Append(" ").Append(i).Append(":").Append(A.low[i]);
                if (A.low[i] != A.upp[i])
                {
                    if (A.upp[i] == INFTY)
                        sb.Append("+");
                    else
                        sb.Append(A.upp[i]);
                }
                sb.Append(" ");
            }
            sb.Append("\n");
            Out.Write(sb.ToString());
        }

        private static void Indent(int n, string s)
        {
            for (int i = 1; i <= n; ++i)
                Out.Write("  ");
            Out.Write(s);
        }

        // -------- Reduce --------
        private static void ReduceInit()
        {
            Out.WriteLine("Reading unavoidable set from file `" + UNAVSET + "'.");
            Out.Flush();
            try
            {
                using (var f = new StreamReader(UNAVSET))
                {
                    noconf = 0;
                    while (!ReadConf(f))
                    {
                        if (noconf >= CONFS)
                        {
                            Out.Flush();
                            Die(24, "More than " + CONFS.ToString(CultureInfo.InvariantCulture) + " configurations");
                        }
                        GetQuestion(confCurrent, redquestions[noconf]);
                        Radius(confCurrent);
                        conf[noconf] = (int[,])confCurrent.Clone();
                        noconf++;
                    }
                }
            }
            catch (FatalException)
            {
                throw;
            }
            catch (Exception)
            {
                Out.Flush();
                Die(23, "Unable to open file " + UNAVSET + " for reading");
            }
            Out.WriteLine("Total of " + noconf.ToString(CultureInfo.InvariantCulture) + " configurations.");
            Out.Flush();
        }

        private static int ReduceTest(Axle A, int lineno, int print)
        {
            if (print != 0)
                Out.WriteLine("Testing reducibility. Putting input axle on stack.");
            astack[0].CopyFrom(A);
            int naxles = 1;
            while (naxles > 0)
            {
                bAxle.CopyFrom(astack[--naxles]);
                if (print != 0)
                {
                    Out.Write("Axle from stack:");
                    PrintAxle(bAxle);
                }
                Getadjmat(bAxle, adjmatReduce);
                GetEdgelist(bAxle);

                int h;
                for (h = 0; h < noconf; h++)
                    if (SubConf(adjmatReduce, bAxle.upp, redquestions[h]))
                        break;
                if (h == noconf)
                {
                    if (print != 0)
                        Out.WriteLine("Not reducible");
                    return 0;
                }

                int redverts = redquestions[h][1].u;
                int redring = redquestions[h][1].v;

                if (print != 0)
                {
                    Out.Write("Conf(" + (h / 70 + 1) + "," + ((h % 70) / 7 + 1) + "," + (h % 7 + 1) + "): ");
                    for (int j = 1; j <= redverts; j++)
                        if (image[j] != -1)
                            Out.Write(" " + image[j] + "(" + j + ")");
                    Out.WriteLine();
                }
                CheckIso(conf[h], bAxle, lineno);

                for (int i = redring + 1; i <= redverts; i++)
                {
                    int v = image[i];
                    if (bAxle.low[v] == bAxle.upp[v])
                        continue;
                    if (print != 0)
                        Out.WriteLine("Lowering upper bound of vertex " + v + " to " + (bAxle.upp[v] - 1) + " and adding to stack");
                    if (naxles >= MAXASTACK)
                    {
                        Out.Flush();
                        Die(42, "More than " + MAXASTACK.ToString(CultureInfo.InvariantCulture) +
                                " elements in axle stack needed");
                    }
                    astack[naxles].CopyFrom(bAxle);
                    astack[naxles].upp[v] = bAxle.upp[v] - 1;
                    naxles++;
                }
            }
            if (print != 0)
                Out.WriteLine("All possibilities for lower degrees tested");
            return 1;
        }

        private static void CheckIso(int[,] L, Axle A, int lineno)
        {
            int deg = A.low[0];
            int verts = L[0, 0];
            int ring = L[0, 1];
            Getadjmat(A, adjmatIso);
            for (int u = 0; u <= 5 * deg; u++)
                for (int v = 0; v <= 5 * deg; v++)
                    xIso[u, v] = 0;
            for (int fu = 0; fu <= 5 * deg; fu++)
                usedIso[fu] = 0;

            for (int u = ring + 1; u <= verts; u++)
            {
                int fu = image[u];
                if (fu < 0 || fu > 5 * deg || usedIso[fu] != 0)
                    Error("Isomorphism error 1", lineno);
                usedIso[fu] = 1;
                if (L[u, 0] != A.upp[fu])
                    Error("Isomorphism error 2", lineno);
                if (fu > 2 * deg)
                {
                    int i = (fu - 1) % deg + 1;
                    if (A.low[i] != A.upp[i] || A.low[i] < (fu - 1) / deg + 4)
                        Error("Isomorphism error 3", lineno);
                }
            }

            for (int i = 1; i <= deg; i++)
                if (usedIso[i] == 0 && usedIso[deg + i] != 0 &&
                    usedIso[i == 1 ? 2 * deg : deg + i - 1] != 0)
                    Error("Isomorphism error 4", lineno);

            for (int u = ring + 1; u <= verts; u++)
            {
                int d = L[u, 0];
                int worried = L[u, d] > ring ? 0 : 1;
                for (int i = 1; i <= L[u, 0]; i++)
                {
                    int v = L[u, i];
                    if (v <= ring)
                    {
                        worried = 1;
                        continue;
                    }
                    int xx, yy;
                    if (image[0] != 0)
                    {
                        xx = image[u];
                        yy = image[v];
                    }
                    else
                    {
                        xx = image[v];
                        yy = image[u];
                    }
                    xIso[xx, yy] = 1;
                    int w = L[u, i < d ? i + 1 : 1];
                    if (w <= ring)
                    {
                        if (worried != 0)
                            Error("Isomorphism error 5", lineno);
                        continue;
                    }
                    worried = 0;
                    if (adjmatIso[xx, yy] != image[w])
                        Error("Isomorphism error 6", lineno);
                }
            }

            for (int i = 1; i <= deg; i++)
            {
                InduCheck(usedIso[0] != 0, usedIso[i] != 0, xIso[0, i], lineno);
                int h = i == 1 ? deg : i - 1;
                InduCheck(usedIso[h] != 0, usedIso[i] != 0, xIso[h, i], lineno);
                int a = h + deg;
                InduCheck(usedIso[h] != 0, usedIso[a] != 0, xIso[h, a], lineno);
                InduCheck(usedIso[i] != 0, usedIso[a] != 0, xIso[i, a], lineno);
                if (A.low[i] != A.upp[i])
                    continue;
                int bb = deg + i;
                if (A.low[i] == 5)
                {
                    InduCheck(usedIso[a] != 0, usedIso[bb] != 0, xIso[a, bb], lineno);
                    continue;
                }
                int c = 2 * deg + i;
                InduCheck(usedIso[a] != 0, usedIso[c] != 0, xIso[a, c], lineno);
                InduCheck(usedIso[c] != 0, usedIso[i] != 0, xIso[c, i], lineno);
                if (A.low[i] == 6)
                {
                    InduCheck(usedIso[c] != 0, usedIso[bb] != 0, xIso[c, bb], lineno);
                    continue;
                }
                int d = 3 * deg + i;
                InduCheck(usedIso[c] != 0, usedIso[d] != 0, xIso[c, d], lineno);
                InduCheck(usedIso[d] != 0, usedIso[i] != 0, xIso[d, i], lineno);
                if (A.low[i] == 7)
                {
                    InduCheck(usedIso[d] != 0, usedIso[bb] != 0, xIso[d, bb], lineno);
                    continue;
                }
                int e = 4 * deg + i;
                if (A.low[i] != 8)
                    Error("Unexpected error in CheckIso", lineno);
                InduCheck(usedIso[e] != 0, usedIso[d] != 0, xIso[e, d], lineno);
                InduCheck(usedIso[e] != 0, usedIso[i] != 0, xIso[e, i], lineno);
                InduCheck(usedIso[e] != 0, usedIso[bb] != 0, xIso[e, bb], lineno);
            }
        }

        private static void InduCheck(bool aa, bool bb, int cc, int lineno)
        {
            if (aa && bb && cc != 1)
                Error("Isomorphism not induced", lineno);
        }

        // -------- adjacency and fans --------
        private static void Getadjmat(Axle A, int[,] adjmat)
        {
            int deg = A.low[0];
            for (int a = 0; a < CARTVERT; a++)
                for (int b = 0; b < CARTVERT; b++)
                    adjmat[a, b] = -1;
            for (int i = 1; i <= deg; i++)
            {
                int h = (i == 1) ? deg : i - 1;
                adjmat[0, h] = i;
                adjmat[i, 0] = h;
                adjmat[h, i] = 0;
                int a = deg + h;
                adjmat[i, h] = a;
                adjmat[a, i] = h;
                adjmat[h, a] = i;
                if (A.upp[i] < 9)
                    DoFan(deg, i, A.upp[i], adjmat);
            }
        }

        private static void DoFan(int deg, int i, int k, int[,] adjmat)
        {
            int a = i == 1 ? 2 * deg : deg + i - 1;
            int b = deg + i;
            if (k == 5)
            {
                adjmat[i, a] = b; adjmat[a, b] = i; adjmat[b, i] = a;
                return;
            }
            int c = 2 * deg + i;
            adjmat[i, a] = c; adjmat[a, c] = i; adjmat[c, i] = a;
            if (k == 6)
            {
                adjmat[i, c] = b; adjmat[c, b] = i; adjmat[b, i] = c;
                return;
            }
            int d = 3 * deg + i;
            adjmat[i, c] = d; adjmat[c, d] = i; adjmat[d, i] = c;
            if (k == 7)
            {
                adjmat[i, d] = b; adjmat[d, b] = i; adjmat[b, i] = d;
                return;
            }
            int e = 4 * deg + i;
            adjmat[i, d] = e; adjmat[d, e] = i; adjmat[e, i] = d;
            adjmat[i, e] = b; adjmat[e, b] = i; adjmat[b, i] = e;
        }

        private static void Radius(int[,] L)
        {
            int verts = L[0, 0];
            int ring = L[0, 1];
            for (int u = ring + 1; u <= verts; u++)
            {
                for (int v = ring + 1; v <= verts; v++)
                    reached[v] = 0;
                reached[u] = 1;
                for (int i = 1; i <= L[u, 0]; i++)
                {
                    int v = L[u, i];
                    reached[v] = 1;
                    if (v > ring)
                        for (int j = 1; j <= L[v, 0]; j++)
                            reached[L[v, j]] = 1;
                }
                int vv = ring + 1;
                for (; vv <= verts; vv++)
                    if (reached[vv] == 0)
                        break;
                if (vv == verts + 1)
                    return;
            }
            Out.Flush();
            Die(38, "A configuration does not have radius at most two");
        }

        private static readonly int[,] confCurrent = new int[VERTS, DEG];

        // -------- ReadConf (same format as reduce.c) --------
        private static bool ReadConf(TextReader f)
        {
            string name;
            while (true)
            {
                name = f.ReadLine();
                if (name == null)
                    return true;
                int p = 0;
                while (p < name.Length && (name[p] == ' ' || name[p] == '\t')) p++;
                if (p < name.Length && name[p] != '\r' && name[p] != '\n')
                    break;
            }
            string s = f.ReadLine();
            if (s == null)
                Die(11, "Error on line 2 while reading " + name);
            List<int> v = ParseInts(s);
            if (v.Count < 4)
                Die(11, "Error on line 2 while reading " + name);
            confCurrent[0, 0] = v[0];
            confCurrent[0, 1] = v[1];
            confCurrent[0, 2] = v[2];
            confCurrent[0, 3] = v[3];
            int n = confCurrent[0, 0], r = confCurrent[0, 1];
            if (n >= VERTS)
                Die(17, name + " has more than " + (VERTS - 1) + " vertices");

            s = f.ReadLine();
            if (s == null)
                Die(13, "Error on line 3 while reading " + name);
            List<int> cv = ParseInts(s);
            int items = Math.Min(cv.Count, 9);
            for (int k = 0; k < items; k++)
                confCurrent[0, 4 + k] = cv[k];
            if (2 * confCurrent[0, 4] + 1 != items)
                Die(13, "Error on line 3 while reading " + name);

            for (int row = 1; row <= n; row++)
            {
                s = f.ReadLine();
                if (s == null)
                    Die(14, "Error while reading vertex " + row + " of " + name);
                List<int> nums = ParseInts(s);
                if (nums.Count < 2 || nums[0] != row)
                    Die(14, "Error while reading vertex " + row + " of " + name);
                confCurrent[row, 0] = nums[1];
                if (confCurrent[row, 0] >= DEG)
                    Die(14, "Vertex degree larger than " + (DEG - 1) + " in " + name);
                if (nums.Count < 2 + confCurrent[row, 0])
                    Die(15, "Error while reading neighbour of " + row + " of " + name);
                for (int j = 1; j <= confCurrent[row, 0]; j++)
                    confCurrent[row, j] = nums[j + 1];
            }

            int idx = 1;
            while (idx <= n)
            {
                s = f.ReadLine();
                if (s == null)
                    Die(17, "Error while reading coordinates of " + name);
                List<int> nums = ParseInts(s);
                if (nums.Count == 0)
                    Die(17, "Error while reading coordinates of " + name);
                idx += Math.Min(nums.Count, 8);
            }
            s = f.ReadLine();
            if (s == null || s.TrimStart(' ', '\t').Length != 0)
                Die(18, "No blank line following configuration " + name);

            if (r < 2 || n <= r) ReadErr(1, name);
            for (int i = 1; i <= r; i++)
                if (confCurrent[i, 0] < 3 || confCurrent[i, 0] >= n) ReadErr(2, name);
            for (int i = r + 1; i <= n; i++)
                if (confCurrent[i, 0] < 5 || confCurrent[i, 0] >= n) ReadErr(2, name);
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= confCurrent[i, 0]; j++)
                    if (confCurrent[i, j] < 1 || confCurrent[i, j] > n) ReadErr(3, name);
            for (int i = 1; i <= r; i++)
            {
                if (confCurrent[i, 1] != (i == r ? 1 : i + 1)) ReadErr(4, name);
                if (confCurrent[i, confCurrent[i, 0]] != (i == 1 ? r : i - 1)) ReadErr(4, name);
                for (int j = 2; j < confCurrent[i, 0]; j++)
                    if (confCurrent[i, j] <= r || confCurrent[i, j] > n) ReadErr(4, name);
            }
            int ksum = 0;
            for (int i = 1; i <= n; i++) ksum += confCurrent[i, 0];
            if (ksum != 6 * (n - 1) - 2 * r) ReadErr(5, name);
            for (int i = r + 1; i <= n; i++)
            {
                int k = 0;
                int d = confCurrent[i, 0];
                for (int j = 1; j <= d; j++)
                {
                    int next = j < d ? j + 1 : 1;
                    if (confCurrent[i, j] > r && confCurrent[i, next] <= r)
                    {
                        k++;
                        int next2 = j < d - 1 ? j + 2 : j + 2 - d;
                        if (confCurrent[i, next2] <= r) k++;
                    }
                }
                if (k > 2) ReadErr(6, name);
            }
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= confCurrent[i, 0]; j++)
                {
                    int aa;
                    if (j == confCurrent[i, 0])
                    {
                        if (i <= r) continue;
                        aa = confCurrent[i, 1];
                    }
                    else aa = confCurrent[i, j + 1];
                    int k = confCurrent[i, j];
                    int p;
                    for (p = 1; p < confCurrent[k, 0]; p++)
                        if (aa == confCurrent[k, p] && i == confCurrent[k, p + 1]) break;
                    if (p == confCurrent[k, 0] &&
                        (aa != confCurrent[k, p] || i != confCurrent[k, 1])) ReadErr(7, name);
                }
            return false;
        }

        private static void ReadErr(int n, string name)
        {
            Out.WriteLine("Error " + n.ToString(CultureInfo.InvariantCulture) +
                          " while reading configuration " + name);
            DieSilent(57);
        }

        // -------- ReadOutlets / DoOutlet --------
        private static readonly int[] Udefault = { 0, 0, 0, 1, 0, 3, 2, 1, 4, 3, 8, 3, 0, 0, 5, 6, 15 };
        private static readonly int[] Vdefault = { 0, 0, 1, 0, 2, 0, 1, 3, 2, 5, 2, 9, 4, 12, 0, 1, 1 };

        private static int ReadOutlets(Axle A)
        {
            List<string> lines;
            try
            {
                lines = new List<string>(File.ReadAllLines(RULEFILE));
            }
            catch (Exception)
            {
                Out.Flush();
                Die(405, "Unable to open file " + RULEFILE + " for reading");
                return 0;
            }
            Out.WriteLine("Reading rules from file `" + RULEFILE + "'.");
            Out.Flush();

            int n = -1;
            int nouts = 0, norules = 0;
            var z = new int[17];
            var b = new int[17];
            for (int idx = 0; idx < lines.Count; idx++)
            {
                int lineno = idx + 1;
                string line = lines[idx].TrimStart(' ', '\t');
                if (line.Length == 0 || line[0] == '#' || line[0] == '\\')
                    continue;
                norules++;
                List<int> first = ParseInts(line);
                if (first.Count < 1)
                    Error("Unable to read first line of rule", lineno);
                int number = first[0];
                bool invert = line.IndexOf("invert", StringComparison.OrdinalIgnoreCase) >= 0;
                if (number == 0)
                    Error("Rule has number zero", lineno);

                if (invert)
                {
                    if (n < 0)
                        Error("Illegal rule reference", lineno);
                    if (nouts >= MAXOUTLETS - 2)
                        Error("Too many outlets", lineno);
                    if (DoOutlet(A, number, Vdefault, Udefault, z, b, outlet[nouts], lineno) != 0) nouts++;
                    if (DoOutlet(A, -number, Vdefault, Udefault, z, b, outlet[nouts], lineno) != 0) nouts++;
                }
                else
                {
                    if (first.Count < 3)
                        Error("Unable to read source or sink", lineno);
                    b[0] = first[1];
                    b[1] = first[2];
                    if (idx + 1 >= lines.Count)
                        Error("Unexpected end of rule file", lineno);
                    idx++;
                    lineno++;
                    List<int> nums = ParseInts(lines[idx]);
                    n = 2;
                    for (int q = 0; q + 1 < nums.Count; q += 2)
                    {
                        if (n > 16)
                            Error("Too many vertices in a rule", lineno);
                        z[n] = nums[q];
                        b[n] = nums[q + 1];
                        if (z[n] < 0 || z[n] > 16)
                            Error("Illegal entry in rule file", lineno);
                        n++;
                    }
                    z[0] = n;
                    if (nouts >= MAXOUTLETS - 2)
                        Error("Too many outlets", lineno);
                    if (DoOutlet(A, number, Udefault, Vdefault, z, b, outlet[nouts], lineno) != 0) nouts++;
                    if (DoOutlet(A, -number, Udefault, Vdefault, z, b, outlet[nouts], lineno) != 0) nouts++;
                }
            }
            Out.WriteLine("Total of " + norules.ToString(CultureInfo.InvariantCulture) +
                          " rules resulted in " + nouts.ToString(CultureInfo.InvariantCulture) +
                          " outlets of degree " + A.low[0].ToString(CultureInfo.InvariantCulture) + ".");
            Out.Flush();
            return nouts;
        }

        private static int DoOutlet(Axle A, int number, int[] X, int[] Y, int[] z, int[] b, Outlet T, int lineno)
        {
            int deg = A.low[0];
            Getadjmat(A, adjmatOutlet);
            T.nolines = z[0] - 1;
            T.number = number;
            var phi = new int[17];
            for (int i = 0; i < 17; i++) phi[i] = -1;
            int k;
            if (number > 0)
            {
                phi[0] = 1; phi[1] = 0; T.value = 1; k = 1;
            }
            else
            {
                phi[0] = 0; phi[1] = 1; T.value = -1; k = 0;
            }
            T.pos[0] = 1;

            int i2 = 0;
            for (int j = 0; j < z[0]; i2++, j++)
            {
                T.low[i2] = b[j] / 10;
                T.upp[i2] = b[j] % 10;
                if (T.upp[i2] == 9) T.upp[i2] = INFTY;
                if (T.low[i2] == 0) T.low[i2] = T.upp[i2];
                if (T.low[i2] > T.upp[i2])
                    Error("Condition (T2) from def of outlet violated", lineno);
                if (T.low[i2] < 5 || T.low[i2] > 9 || T.upp[i2] > INFTY || T.upp[i2] == 9)
                    Error("Condition (T3) from def of outlet violated", lineno);
                if (j == k)
                {
                    if (T.low[k] > deg || T.upp[k] < deg)
                        return 0;
                    i2--;
                    continue;
                }
                if (j >= 2)
                {
                    int u = phi[X[z[j]]];
                    int v = phi[Y[z[j]]];
                    if (u < 0 || u > 5 * deg || v < 0 || v > 5 * deg)
                        Error("Rule references illegal vertex", lineno);
                    T.pos[i2] = phi[z[j]] = adjmatOutlet[u, v];
                }
                int uu = T.pos[i2];
                if (uu <= 0 || uu > 5 * deg)
                    Error("Rule uses illegal vertex", lineno);
                if (uu <= deg && T.low[i2] == T.upp[i2])
                    DoFan(deg, uu, T.low[i2], adjmatOutlet);
            }
            return 1;
        }

        // -------- GetQuestion --------
        private static void GetQuestion(int[,] L, Query[] Q)
        {
            int nverts = Q[1].u = L[0, 0];
            int ring = Q[1].v = L[0, 1];
            var found = new int[VERTS];
            for (int v = 0; v <= nverts; v++) found[v] = 0;

            int max = 0, best = 0;
            for (int v = ring + 1; v <= nverts; v++)
                if (L[v, 0] > max) { max = L[v, 0]; best = v; }
            Q[0].z = best;
            Q[0].xi = L[best, 0];
            found[best] = 1;

            max = 0;
            int secondbest = 0;
            for (int i = 1; i <= L[best, 0]; i++)
            {
                int v = L[best, i];
                if (v <= ring) continue;
                if (L[v, 0] > max) { max = L[v, 0]; secondbest = v; }
            }
            Q[1].z = secondbest;
            Q[1].xi = L[secondbest, 0];
            found[secondbest] = 1;

            int nfound = 2;
            for (int search = 0; search < nfound; search++)
            {
                int v = Q[search].z;
                if (v <= ring) continue;
                int d = L[v, 0];
                // C: for (i = 1; !found[L[v][i]]; i++) -- stops at the first
                // neighbour that is already found.
                int i = 1;
                while (found[L[v, i]] == 0) i++;

                int u = 0, j = 0;
                int h = (i == 1) ? d : i - 1;
                for (; h != i; h = (h == 1) ? d : h - 1)
                {
                    u = L[v, h];
                    if (u <= ring) break;
                    if (found[u] != 0) continue;
                    Q[nfound].z = u;
                    Q[nfound].xi = u > ring ? L[u, 0] : 0;
                    Q[nfound].u = L[v, h == d ? 1 : h + 1];
                    Q[nfound].v = v;
                    nfound++;
                    found[u] = 1;
                }
                if (h == i) continue;

                for (j = (i == d) ? 1 : i + 1; ; j = (j == d) ? 1 : j + 1)
                {
                    int w = L[v, j];
                    if (w <= ring) break;
                    if (found[w] != 0) continue;
                    Q[nfound].z = w;
                    Q[nfound].xi = w > ring ? L[w, 0] : 0;
                    Q[nfound].u = v;
                    Q[nfound].v = L[v, j == 1 ? d : j - 1];
                    nfound++;
                    found[w] = 1;
                }
                int rr = h >= j ? h - j : h - j + d;
                if (rr <= 2) continue;
                Q[nfound].z = u;
                Q[nfound].xi = u > ring ? L[u, 0] : 0;
                Q[nfound].u = L[v, h == d ? 1 : h + 1];
                Q[nfound].v = v;
                nfound++;
                for (int g = (h == 1) ? d : h - 1; g != j; g = (g == 1) ? d : g - 1)
                {
                    int t = L[v, g];
                    if (t <= ring || found[t] != 0)
                    {
                        Out.WriteLine("Error in getquestions");
                        DieSilent(1);
                    }
                    Q[nfound].z = t;
                    Q[nfound].xi = t > ring ? L[t, 0] : 0;
                    Q[nfound].u = Q[nfound - 1].z;
                    Q[nfound].v = v;
                    nfound++;
                    found[t] = 1;
                }
            }
            Q[nfound].u = -1;
        }

        // -------- edgelist / subconfiguration search --------
        private static void GetEdgelist(Axle A)
        {
            int deg = A.upp[0];
            for (int a = 5; a <= 11; a++)
                for (int bb = 5; bb <= 8 && bb <= a; bb++)
                    edgelist[a, bb, 0] = 0;
            for (int i = 1; i <= deg; i++)
            {
                AddToList(0, i, A.upp);
                int h = (i == 1) ? deg : i - 1;
                AddToList(i, h, A.upp);
                int a = deg + h;
                int b = deg + i;
                AddToList(i, a, A.upp);
                AddToList(i, b, A.upp);
                if (A.low[i] != A.upp[i]) continue;
                if (A.upp[i] == 5)
                {
                    AddToList(a, b, A.upp);
                    continue;
                }
                int c = 2 * deg + i;
                AddToList(a, c, A.upp);
                AddToList(i, c, A.upp);
                if (A.upp[i] == 6)
                {
                    AddToList(b, c, A.upp);
                    continue;
                }
                int d = 3 * deg + i;
                AddToList(c, d, A.upp);
                AddToList(i, d, A.upp);
                if (A.upp[i] == 7)
                {
                    AddToList(b, d, A.upp);
                    continue;
                }
                if (A.upp[i] != 8)
                {
                    Out.Flush();
                    Die(36, "Unexpected error in `GetEdgeList'");
                }
                int e = 4 * deg + i;
                AddToList(d, e, A.upp);
                AddToList(i, e, A.upp);
                AddToList(b, e, A.upp);
            }
        }

        private static void AddToList(int u, int v, int[] degree)
        {
            int a = degree[u];
            int b = degree[v];
            if (a >= b && b <= 8 && a <= 11 && (a <= 8 || u == 0))
            {
                if (edgelist[a, b, 0] + 2 >= MAXELIST)
                {
                    Out.Flush();
                    Die(39, "More than " + MAXELIST.ToString(CultureInfo.InvariantCulture) +
                            " entries in edgelist needed");
                }
                edgelist[a, b, 0]++;
                edgelist[a, b, edgelist[a, b, 0]] = u;
                edgelist[a, b, 0]++;
                edgelist[a, b, edgelist[a, b, 0]] = v;
            }
            if (b >= a && a <= 8 && b <= 11 && (b <= 8 || v == 0))
            {
                if (edgelist[b, a, 0] + 2 >= MAXELIST)
                {
                    Out.Flush();
                    Die(41, "More than " + MAXELIST.ToString(CultureInfo.InvariantCulture) +
                            " entries in edgelist needed");
                }
                edgelist[b, a, 0]++;
                edgelist[b, a, edgelist[b, a, 0]] = v;
                edgelist[b, a, 0]++;
                edgelist[b, a, edgelist[b, a, 0]] = u;
            }
        }

        private static bool RootedSubConf(int[] degree, int[,] adjmat, Query[] question, int x, int y, int clockwise)
        {
            int deg = degree[0];
            for (int j = 0; j < CARTVERT; j++)
            {
                usedRooted[j] = 0;
                image[j] = -1;
            }
            image[0] = clockwise;
            image[question[0].z] = x;
            image[question[1].z] = y;
            usedRooted[x] = 1;
            usedRooted[y] = 1;
            for (int qi = 2; question[qi].u >= 0; qi++)
            {
                Query Q = question[qi];
                int w = clockwise != 0
                    ? adjmat[image[Q.u], image[Q.v]]
                    : adjmat[image[Q.v], image[Q.u]];
                if (w == -1)
                    return false;
                if (Q.xi != 0 && Q.xi != degree[w])
                    return false;
                if (usedRooted[w] != 0)
                    return false;
                image[Q.z] = w;
                usedRooted[w] = 1;
            }
            for (int j = 1; j <= deg; j++)
                if (usedRooted[j] == 0 && usedRooted[deg + j] != 0 &&
                    usedRooted[j == 1 ? 2 * deg : deg + j - 1] != 0)
                    return false;
            return true;
        }

        private static bool SubConf(int[,] adjmat, int[] degree, Query[] question)
        {
            int p = edgelist[question[0].xi, question[1].xi, 0];
            for (int i = 1; i <= p; i++)
            {
                int x = edgelist[question[0].xi, question[1].xi, i++];
                int y = edgelist[question[0].xi, question[1].xi, i];
                if (RootedSubConf(degree, adjmat, question, x, y, 1) ||
                    RootedSubConf(degree, adjmat, question, x, y, 0))
                    return true;
            }
            return false;
        }
    }
}
