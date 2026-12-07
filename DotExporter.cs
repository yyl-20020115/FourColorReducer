using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FourColorReducer
{
    /// <summary>Options controlling DOT generation.</summary>
    public sealed class DotOptions
    {
        /// <summary>Graph name prefix. Default "cfg".</summary>
        public string GraphNamePrefix { get; set; } = "cfg";

        /// <summary>Include embedding coordinates in tooltips. Default true.</summary>
        public bool IncludeCoordinates { get; set; } = true;

        /// <summary>
        /// Pin vertex positions to the coordinates decoded from unavoidable.conf
        /// (1024*x + y) instead of letting Graphviz choose a layout. Default true.
        /// </summary>
        public bool UsePositionsFromConf { get; set; } = true;

        /// <summary>Use distinct styling for ring vertices/edges. Default true.</summary>
        public bool HighlightRing { get; set; } = true;

        /// <summary>Draw contraction pairs as dashed edges. Default true.</summary>
        public bool ShowContraction { get; set; } = true;

        /// <summary>Maximum configurations emitted by ConfigurationSet.ToDot. 0 = all.</summary>
        public int MaxConfigurations { get; set; } = 0;

        /// <summary>Graphviz layout engine: neato (default), dot, fdp, circo, twopi,
        /// or "pos" to use the coordinates from unavoidable.conf directly (neato -n2).</summary>
        public string Layout { get; set; } = "neato";

        /// <summary>Document title for the generated graph.</summary>
        public string Title { get; set; } = null;

        public static DotOptions Default => new DotOptions();
    }

    /// <summary>Convert Configuration objects into Graphviz DOT source.</summary>
    public static class DotExporter
    {
        private static string Esc(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"")
                    .Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string Q(string s) => "\"" + Esc(s) + "\"";

        /// <summary>
        /// Produce a DOT graph for one configuration.  Ring vertices (1..r)
        /// are filled blue and joined by thick edges; interior vertices are
        /// filled yellow; contraction pairs are drawn as red dashed edges.
        /// </summary>
        public static string ToDot(Configuration cfg, DotOptions options = null)
        {
            if (cfg == null) throw new ArgumentNullException(nameof(cfg));
            options = options ?? DotOptions.Default;

            string graphName = options.GraphNamePrefix + "_" + Sanitize(cfg.Name);
            var sb = new StringBuilder();
            sb.Append("graph ").Append(graphName).AppendLine(" {");
            sb.Append("  label=").AppendLine(Q(
                options.Title ?? (cfg.Name + "  (n=" + cfg.VertexCount +
                                  ", r=" + cfg.RingSize +
                                  ", extendable=" + cfg.ExtendableColorings + ")")));
            sb.AppendLine("  labelloc=\"t\";");
            sb.AppendLine("  node [shape=circle, width=0.42, height=0.42, fixedsize=true, fontsize=9];");
            sb.AppendLine("  edge [color=\"#718096\", penwidth=1.1];");
            sb.AppendLine();

            // nodes
            foreach (var v in cfg.Vertices)
            {
                bool ring = options.HighlightRing && cfg.IsRing(v.Id);
                var attrs = new List<string>();
                attrs.Add("label=" + Q(v.Id.ToString(CultureInfo.InvariantCulture)));
                if (ring)
                {
                    attrs.Add("style=filled");
                    attrs.Add("fillcolor=\"#9dc9f2\"");
                    attrs.Add("color=\"#205a92\"");
                    attrs.Add("penwidth=2.0");
                }
                else
                {
                    attrs.Add("style=filled");
                    attrs.Add("fillcolor=\"#f7e5a5\"");
                    attrs.Add("color=\"#9a7d21\"");
                    attrs.Add("penwidth=1.2");
                }
                if (options.UsePositionsFromConf)
                {
                    attrs.Add("pos=" + Q(v.X + "," + v.Y));
                }
                if (options.IncludeCoordinates && v.Id - 1 < cfg.Coordinates.Count)
                    attrs.Add("tooltip=" + Q("vertex " + v.Id + ", degree " + v.Degree +
                                             ", coord 1024*" + v.X + "+" + v.Y));
                else
                    attrs.Add("tooltip=" + Q("vertex " + v.Id + ", degree " + v.Degree));

                sb.Append("  ").Append(v.Id).Append(" [").Append(string.Join(", ", attrs)).AppendLine("];");
            }
            sb.AppendLine();

            // edges
            foreach (var e in cfg.Edges)
            {
                bool ringEdge = options.HighlightRing && cfg.IsRingEdge(e.U, e.V);
                if (ringEdge)
                    sb.Append("  ").Append(e.U).Append(" -- ").Append(e.V)
                      .AppendLine(" [color=\"#205a92\", penwidth=3.0];");
                else
                    sb.Append("  ").Append(e.U).Append(" -- ").Append(e.V).AppendLine(";");
            }

            if (options.ShowContraction && cfg.Contraction.Count > 0)
            {
                sb.AppendLine();
                foreach (var p in cfg.Contraction)
                    sb.Append("  ").Append(p.U).Append(" -- ").Append(p.V)
                      .AppendLine(" [style=dashed, color=\"#d33b3b\", penwidth=2.2, constraint=false];");
            }

            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// Produce one DOT digraph containing one cluster per configuration.
        /// By default only the first 12 configurations are emitted; set
        /// MaxConfigurations = 0 to include all 633 (large file).
        /// </summary>
        public static string ToDot(ConfigurationSet set, DotOptions options = null)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            options = options ?? DotOptions.Default;

            int limit = options.MaxConfigurations > 0
                ? Math.Min(options.MaxConfigurations, set.Configurations.Count)
                : set.Configurations.Count;

            var sb = new StringBuilder();
            sb.AppendLine("graph unavoidable_set {");
            sb.Append("  label=").AppendLine(Q(options.Title ??
                "unavoidable.conf — " + set.Configurations.Count + " configurations"));
            sb.AppendLine("  labelloc=\"t\";");
            sb.AppendLine("  node [shape=circle, width=0.28, height=0.28, fixedsize=true, fontsize=7];");
            sb.AppendLine();

            for (int i = 0; i < limit; i++)
            {
                var cfg = set.Configurations[i];
                sb.Append("  subgraph cluster_").Append(i + 1).AppendLine(" {");
                sb.Append("    label=").AppendLine(Q("#" + (i + 1) + " " + cfg.Name +
                    "  (n=" + cfg.VertexCount + ", r=" + cfg.RingSize + ")"));
                sb.AppendLine("    style=filled;");
                sb.AppendLine("    fillcolor=\"#fafafa\";");
                foreach (var v in cfg.Vertices)
                {
                    bool ring = options.HighlightRing && cfg.IsRing(v.Id);
                    sb.Append("    ").Append('c').Append(i + 1).Append('_').Append(v.Id)
                      .Append(" [label=").Append(Q(v.Id.ToString(CultureInfo.InvariantCulture)))
                      .Append(", style=filled, fillcolor=")
                      .Append(Q(ring ? "#9dc9f2" : "#f7e5a5"))
                      .AppendLine("];");
                }
                foreach (var e in cfg.Edges)
                {
                    bool ringEdge = options.HighlightRing && cfg.IsRingEdge(e.U, e.V);
                    sb.Append("    ").Append('c').Append(i + 1).Append('_').Append(e.U)
                      .Append(" -- ").Append('c').Append(i + 1).Append('_').Append(e.V);
                    if (ringEdge)
                        sb.AppendLine(" [color=\"#205a92\", penwidth=2.4];");
                    else
                        sb.AppendLine(" [color=\"#718096\"];");
                }
                foreach (var p in cfg.Contraction)
                    sb.Append("    ").Append('c').Append(i + 1).Append('_').Append(p.U)
                      .Append(" -- ").Append('c').Append(i + 1).Append('_').Append(p.V)
                      .AppendLine(" [style=dashed, color=\"#d33b3b\", penwidth=1.8, constraint=false];");
                sb.AppendLine("  }");
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "conf";
            var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
            return new string(chars);
        }
    }

    /// <summary>Render DOT source to an image using Graphviz's dot executable.</summary>
    public static class GraphvizRenderer
    {
        /// <summary>Find the Graphviz dot executable.</summary>
        public static string FindDot()
        {
            string env = Environment.GetEnvironmentVariable("GRAPHVIZ_DOT");
            if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;

            string[] names = { "dot.exe", "dot" };
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                foreach (string n in names)
                {
                    string candidate = Path.Combine(dir.Trim(), n);
                    if (File.Exists(candidate)) return candidate;
                }
            }

            string[] common =
            {
                @"C:\Program Files (x86)\Graphviz2.38\bin\dot.exe",
                @"C:\Program Files\Graphviz\bin\dot.exe",
                @"C:\Program Files (x86)\Graphviz\bin\dot.exe",
                "/usr/bin/dot", "/usr/local/bin/dot",
            };
            foreach (string candidate in common)
                if (File.Exists(candidate)) return candidate;

            return null;
        }

        /// <summary>Throw a helpful error if Graphviz is unavailable.</summary>
        public static void EnsureAvailable()
        {
            if (FindDot() == null)
                throw new InvalidOperationException(
                    "Graphviz 'dot' executable not found. Install Graphviz and/or set the GRAPHVIZ_DOT environment variable.");
        }

        /// <summary>Render DOT text to an image file (png, svg, pdf, ...).</summary>
        public static void Render(string dotText, string outputPath, string format = "png",
                                  string layout = "neato")
        {
            EnsureAvailable();
            string dotExe = FindDot();
            string dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var psi = new ProcessStartInfo(dotExe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            string engine = string.IsNullOrWhiteSpace(layout) ? "neato" : layout;
            if (string.Equals(engine, "pos", StringComparison.OrdinalIgnoreCase))
            {
                // -n2: do not run a layout, use the pos attributes from the conf file
                engine = "neato";
                psi.ArgumentList.Add("-n2");
            }
            psi.ArgumentList.Add("-K" + engine);
            psi.ArgumentList.Add("-T" + format);
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(Path.GetFullPath(outputPath));

            using (var process = Process.Start(psi))
            {
                if (process == null) throw new InvalidOperationException("Failed to start Graphviz dot.");
                process.StandardInput.Write(dotText);
                process.StandardInput.Close();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("Graphviz dot failed (exit " +
                        process.ExitCode.ToString(CultureInfo.InvariantCulture) + "): " + error.Trim());
            }
        }

        /// <summary>Render one configuration to an image file.</summary>
        public static void Render(Configuration cfg, string outputPath, string format = "png", DotOptions options = null)
        {
            options = options ?? DotOptions.Default;
            Render(DotExporter.ToDot(cfg, options), outputPath, format, options.Layout);
        }

        /// <summary>
        /// Render configurations into a directory, one image per configuration.
        /// Returns the list of generated file paths.
        /// </summary>
        public static List<string> RenderAll(ConfigurationSet set, string directory,
                                             string format = "png", int limit = 0,
                                             DotOptions options = null)
        {
            EnsureAvailable();
            Directory.CreateDirectory(directory);
            int count = limit > 0 ? Math.Min(limit, set.Configurations.Count) : set.Configurations.Count;
            var result = new List<string>();
            for (int i = 0; i < count; i++)
            {
                string file = Path.Combine(directory,
                    "cfg_" + (i + 1).ToString("D4", CultureInfo.InvariantCulture) + "." + format);
                Render(set.Configurations[i], file, format, options);
                result.Add(file);
            }
            return result;
        }
    }
}
