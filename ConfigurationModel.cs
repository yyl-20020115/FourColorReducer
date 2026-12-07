using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FourColorReducer
{
    /// <summary>
    /// One contracted pair (u, v) from line 3 of a configuration block.
    /// Line 3 has the form "k u1 v1 u2 v2 ... uk vk"; k = 0 means no
    /// contraction.  Each pair is kept in the order in which it appears.
    /// </summary>
    public sealed class ContractionPair
    {
        [JsonPropertyName("u")] public int U { get; set; }
        [JsonPropertyName("v")] public int V { get; set; }

        public ContractionPair() { }
        public ContractionPair(int u, int v) { U = u; V = v; }

        public override string ToString() => U + " " + V;
    }

    /// <summary>
    /// A vertex of a configuration.  Original indexing is 1-based: vertex 1
    /// is the first vertex of the ring, vertices 1..r form the ring in
    /// clockwise order, vertices r+1..n are interior vertices.  The neighbour
    /// list is also in clockwise order, as required by reduce.c / discharge.c.
    /// </summary>
    public sealed class ConfigurationVertex
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("degree")] public int Degree { get; set; }
        [JsonPropertyName("neighbors")] public List<int> Neighbors { get; set; } = new List<int>();

        /// <summary>
        /// Drawing coordinates decoded from the conf file: the RSST format
        /// stores each position as the single integer 1024*x + y (0 &lt;= x,y &lt; 1024).
        /// </summary>
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }

        public override string ToString() =>
            Id + " " + Degree + "  " + string.Join(" ", Neighbors);
    }

    /// <summary>
    /// One configuration block of unavoidable.conf.
    ///
    /// Layout of a block (blank line separated):
    ///   line 1 : name
    ///   line 2 : n  r  extendableColourings  maxConsistentSubset
    ///   line 3 : contraction  (0  or  k u1 v1 ... uk vk)
    ///   line 4..n+3 : adjacency rows "id degree nbr1 ... nbrDegree"
    ///   following lines : n embedding coordinates, up to 8 per line
    ///   one blank line
    /// </summary>
    public sealed class Configuration
    {
        /// <summary>The name / weight label, e.g. "0.7322".</summary>
        [JsonPropertyName("name")] public string Name { get; set; } = "";

        /// <summary>Number of vertices of the free completion (n).</summary>
        [JsonPropertyName("vertexCount")] public int VertexCount { get; set; }

        /// <summary>Ring size (r); vertices 1..r are the ring.</summary>
        [JsonPropertyName("ringSize")] public int RingSize { get; set; }

        /// <summary>Number of colourings of the ring that extend.</summary>
        [JsonPropertyName("extendableColorings")] public int ExtendableColorings { get; set; }

        /// <summary>Maximum consistent subset, used as contract[EDGES].</summary>
        [JsonPropertyName("maxConsistentSubset")] public int MaxConsistentSubset { get; set; }

        /// <summary>Contracted vertex pairs; empty when line 3 is "0".</summary>
        [JsonPropertyName("contraction")] public List<ContractionPair> Contraction { get; set; } = new List<ContractionPair>();

        /// <summary>Vertices in 1..n order (index 0 holds vertex 0, unused).</summary>
        [JsonPropertyName("vertices")] public List<ConfigurationVertex> Vertices { get; set; } = new List<ConfigurationVertex>();

        /// <summary>n integer embedding coordinates, in vertex order.</summary>
        [JsonPropertyName("coordinates")] public List<long> Coordinates { get; set; } = new List<long>();

        /// <summary>True when vertex id belongs to the ring (1..r).</summary>
        public bool IsRing(int id) => id >= 1 && id <= RingSize;

        /// <summary>
        /// Enumerate the undirected edges (u,v), u<v, each exactly once.
        /// Ring edges are the consecutive pairs of the ring cycle.
        /// </summary>
        [JsonIgnore]
        public IEnumerable<(int U, int V)> Edges
        {
            get
            {
                var seen = new HashSet<long>();
                foreach (var v in Vertices)
                {
                    foreach (int w in v.Neighbors)
                    {
                        int u = v.Id;
                        long key = ((long)Math.Min(u, w) << 32) | (uint)Math.Max(u, w);
                        if (seen.Add(key))
                            yield return (Math.Min(u, w), Math.Max(u, w));
                    }
                }
            }
        }

        /// <summary>True when (u,v) is an edge of the ring cycle.</summary>
        public bool IsRingEdge(int u, int v)
        {
            if (u > v) { int t = u; u = v; v = t; }
            if (u < 1 || v > RingSize) return false;
            return (v == u + 1) || (u == 1 && v == RingSize);
        }

        /// <summary>Convert this configuration to DOT (Graphviz) source.</summary>
        public string ToDot(DotOptions options = null) => DotExporter.ToDot(this, options);

        /// <summary>Convert to a JSON string.</summary>
        public string ToJson(bool indented = true) =>
            JsonSerializer.Serialize(this, ConfigurationSet.JsonOptions(indented));

        public override string ToString() =>
            Name + "  (n=" + VertexCount + ", r=" + RingSize +
            ", colours=" + ExtendableColorings + ", contracted=" + Contraction.Count + ")";
    }

    /// <summary>The complete set of 633 configurations read from unavoidable.conf.</summary>
    public sealed class ConfigurationSet
    {
        [JsonPropertyName("sourceFile")] public string SourceFile { get; set; } = "";
        [JsonPropertyName("count")] public int Count => Configurations.Count;
        [JsonPropertyName("configurations")] public List<Configuration> Configurations { get; set; } = new List<Configuration>();

        internal static JsonSerializerOptions JsonOptions(bool indented)
        {
            return new JsonSerializerOptions
            {
                WriteIndented = indented,
                PropertyNamingPolicy = null,
                DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            };
        }

        // ----------------------------- conf parsing -----------------------------

        internal static List<long> ParseNumbers(string line)
        {
            var result = new List<long>();
            if (line == null) return result;
            string[] parts = line.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in parts)
            {
                if (long.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
                    result.Add(value);
            }
            return result;
        }

        /// <summary>Read and parse an unavoidable.conf file.</summary>
        public static ConfigurationSet ReadConf(string path)
        {
            using (var reader = new StreamReader(path))
                return ReadConf(reader, path);
        }

        /// <summary>Read and parse configurations from a TextReader.</summary>
        public static ConfigurationSet ReadConf(TextReader reader, string sourceName = "")
        {
            var set = new ConfigurationSet { SourceFile = sourceName ?? "" };

            while (true)
            {
                // name: first non-blank line
                string nameLine = null;
                while ((nameLine = reader.ReadLine()) != null)
                {
                    if (nameLine.Trim().Length != 0) break;
                }
                if (nameLine == null) break; // EOF

                var cfg = new Configuration { Name = nameLine.Trim() };

                // header line
                string s = reader.ReadLine();
                var h = ParseNumbers(s);
                if (h.Count < 4)
                    throw new FormatException("Line 2 of configuration " + cfg.Name + " is invalid.");
                cfg.VertexCount = (int)h[0];
                cfg.RingSize = (int)h[1];
                cfg.ExtendableColorings = (int)h[2];
                cfg.MaxConsistentSubset = (int)h[3];

                // contraction line
                s = reader.ReadLine();
                var c = ParseNumbers(s);
                if (c.Count == 0 || c[0] != (c.Count - 1) / 2)
                    throw new FormatException("Line 3 (contraction) of configuration " + cfg.Name + " is invalid.");
                int k = (int)c[0];
                for (int i = 0; i < k; i++)
                    cfg.Contraction.Add(new ContractionPair((int)c[1 + 2 * i], (int)c[2 + 2 * i]));

                // adjacency rows
                for (int id = 1; id <= cfg.VertexCount; id++)
                {
                    s = reader.ReadLine();
                    var a = ParseNumbers(s);
                    if (a.Count < 2 || a[0] != id || a[1] != a.Count - 2)
                        throw new FormatException("Adjacency row " + id + " of configuration " + cfg.Name + " is invalid.");
                    var vertex = new ConfigurationVertex { Id = id, Degree = (int)a[1] };
                    for (int j = 0; j < vertex.Degree; j++)
                        vertex.Neighbors.Add((int)a[2 + j]);
                    cfg.Vertices.Add(vertex);
                }

                // embedding coordinates: n integers, up to 8 per line
                while (cfg.Coordinates.Count < cfg.VertexCount)
                {
                    s = reader.ReadLine();
                    if (s == null)
                        throw new FormatException("Missing coordinates of configuration " + cfg.Name + ".");
                    var vals = ParseNumbers(s);
                    if (vals.Count == 0)
                        throw new FormatException("Invalid coordinates of configuration " + cfg.Name + ".");
                    cfg.Coordinates.AddRange(vals);
                }
                if (cfg.Coordinates.Count > cfg.VertexCount)
                    cfg.Coordinates.RemoveRange(cfg.VertexCount, cfg.Coordinates.Count - cfg.VertexCount);

                // Decode the RSST drawing coordinates: 1024*x + y, 0 <= x,y < 1024.
                for (int i = 0; i < cfg.Vertices.Count && i < cfg.Coordinates.Count; i++)
                {
                    long coord = cfg.Coordinates[i];
                    cfg.Vertices[i].X = (int)(coord / 1024);
                    cfg.Vertices[i].Y = (int)(coord % 1024);
                }

                // blank separator (EOF is acceptable for a final block)
                s = reader.ReadLine();
                if (s != null && s.Trim().Length != 0)
                    throw new FormatException("No blank line following configuration " + cfg.Name + ".");

                set.Configurations.Add(cfg);
            }
            return set;
        }

        /// <summary>Write this set back to unavoidable.conf format (round-trip).</summary>
        public void WriteConf(string path)
        {
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
                WriteConf(writer);
        }

        /// <summary>Write this set back to unavoidable.conf format.</summary>
        public void WriteConf(TextWriter writer)
        {
            foreach (var cfg in Configurations)
            {
                writer.WriteLine(cfg.Name);
                writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}   {1}   {2}   {3}",
                    cfg.VertexCount, cfg.RingSize, cfg.ExtendableColorings, cfg.MaxConsistentSubset));

                if (cfg.Contraction.Count == 0)
                {
                    writer.WriteLine(" 0");
                }
                else
                {
                    var sb = new StringBuilder();
                    sb.Append(' ').Append(cfg.Contraction.Count);
                    foreach (var p in cfg.Contraction)
                        sb.Append(' ').Append(p.U).Append(' ').Append(p.V);
                    writer.WriteLine(sb.ToString());
                }

                foreach (var v in cfg.Vertices)
                {
                    var sb = new StringBuilder();
                    sb.Append(' ').Append(v.Id).Append("  ").Append(v.Degree).Append('\t');
                    foreach (int w in v.Neighbors) sb.Append(' ').Append(w);
                    writer.WriteLine(sb.ToString());
                }

                for (int i = 0; i < cfg.Coordinates.Count; i += 8)
                {
                    var sb = new StringBuilder();
                    for (int j = i; j < Math.Min(i + 8, cfg.Coordinates.Count); j++)
                        sb.Append(' ').Append(cfg.Coordinates[j].ToString(CultureInfo.InvariantCulture));
                    writer.WriteLine(sb.ToString());
                }
                writer.WriteLine();
            }
        }

        // ------------------------------- JSON -----------------------------------

        /// <summary>Serialize the whole set to a JSON string.</summary>
        public string ToJson(bool indented = true) =>
            JsonSerializer.Serialize(this, JsonOptions(indented));

        /// <summary>Serialize the whole set to a JSON file.</summary>
        public void WriteJson(string path, bool indented = true)
        {
            File.WriteAllText(path, ToJson(indented), new UTF8Encoding(false));
        }

        /// <summary>Deserialize a ConfigurationSet from a JSON string.</summary>
        public static ConfigurationSet FromJson(string json)
        {
            var set = JsonSerializer.Deserialize<ConfigurationSet>(json, JsonOptions(false));
            if (set == null)
                throw new FormatException("JSON did not contain a configuration set.");
            // Keep the object graph consistent after deserialization.
            foreach (var cfg in set.Configurations)
            {
                if (cfg.Vertices == null) cfg.Vertices = new List<ConfigurationVertex>();
                if (cfg.Contraction == null) cfg.Contraction = new List<ContractionPair>();
                if (cfg.Coordinates == null) cfg.Coordinates = new List<long>();
            }
            if (set.Configurations == null) set.Configurations = new List<Configuration>();
            return set;
        }

        /// <summary>Read a ConfigurationSet from a JSON file.</summary>
        public static ConfigurationSet ReadJson(string path)
        {
            return FromJson(File.ReadAllText(path, Encoding.UTF8));
        }

        /// <summary>Convenience: convert a conf file directly to a JSON file.</summary>
        public static void ConfToJson(string confPath, string jsonPath, bool indented = true)
        {
            ReadConf(confPath).WriteJson(jsonPath, indented);
        }

        /// <summary>Convenience: convert a JSON file directly to a conf file.</summary>
        public static void JsonToConf(string jsonPath, string confPath)
        {
            ReadJson(jsonPath).WriteConf(confPath);
        }
    }
}
