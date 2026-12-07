using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FourColorReducer
{
    internal static class Program
    {
        // Command line:
        //   FourColorReducer [configuration-file]
        //   FourColorReducer reduce [configuration-file]
        //   FourColorReducer discharge <presentation-file> [<lineno> <print-mode>]
        //   FourColorReducer model json   <conf> <json>        conf -> JSON
        //   FourColorReducer model conf   <json> <conf>        JSON -> conf
        //   FourColorReducer model info   <conf> [index]       show configuration(s)
        //   FourColorReducer model dot    <conf> <dot> [index|all]
        //   FourColorReducer model image  <conf> <out> [index|all] [png|svg|pdf]
        // With no arguments the original reduce program reads unavoidable.conf.
        private static int Main(string[] args)
        {
            var output = new StreamWriter(
                Console.OpenStandardOutput(),
                new UTF8Encoding(false),
                1 << 16);
            output.AutoFlush = false;
            Reducer.Out = output;
            Discharger.Out = output;

            string mode = args.Length > 0 ? args[0] : "reduce";

            try
            {
                int result;
                if (string.Equals(mode, "model", StringComparison.OrdinalIgnoreCase))
                {
                    string[] rest = new string[Math.Max(0, args.Length - 1)];
                    for (int i = 1; i < args.Length; i++) rest[i - 1] = args[i];
                    result = RunModel(rest, output);
                }
                else if (string.Equals(mode, "discharge", StringComparison.OrdinalIgnoreCase))
                {
                    string[] rest = new string[Math.Max(0, args.Length - 1)];
                    for (int i = 1; i < args.Length; i++) rest[i - 1] = args[i];
                    result = Discharger.Run(rest);
                }
                else
                {
                    string file = "unavoidable.conf";
                    if (string.Equals(mode, "reduce", StringComparison.OrdinalIgnoreCase))
                    {
                        if (args.Length > 1)
                            file = args[1];
                    }
                    else
                    {
                        // Backward compatible: first argument is a config file.
                        file = mode;
                    }
                    if (!File.Exists(file))
                    {
                        output.WriteLine("Can't open " + file);
                        output.Flush();
                        return 1;
                    }
                    Reducer.Run(file);
                    result = 0;
                }
                output.Flush();
                return result;
            }
            catch (FatalException ex)
            {
                output.Flush();
                if (!ex.SuppressMessage)
                {
                    TextWriter target = ex.ToStderr ? Console.Error : output;
                    target.WriteLine(ex.Message);
                    target.Flush();
                }
                return ex.Code;
            }
            catch (Exception ex)
            {
                output.Flush();
                output.WriteLine("Error: " + ex.Message);
                output.Flush();
                return 2;
            }
        }

        private static int RunModel(string[] args, TextWriter output)
        {
            if (args.Length == 0)
            {
                PrintModelUsage(output);
                return 1;
            }

            string sub = args[0];
            if (string.Equals(sub, "json", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) { PrintModelUsage(output); return 1; }
                ConfigurationSet.ConfToJson(args[1], args[2]);
                output.WriteLine("JSON written to " + args[2]);
                return 0;
            }
            if (string.Equals(sub, "conf", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) { PrintModelUsage(output); return 1; }
                ConfigurationSet.JsonToConf(args[1], args[2]);
                output.WriteLine("conf written to " + args[2]);
                return 0;
            }
            if (string.Equals(sub, "info", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2) { PrintModelUsage(output); return 1; }
                var set = ConfigurationSet.ReadConf(args[1]);
                output.WriteLine(set.SourceFile + ": " + set.Configurations.Count + " configurations");
                if (args.Length >= 3)
                {
                    int idx = int.Parse(args[2], CultureInfo.InvariantCulture);
                    var cfg = set.Configurations[idx - 1];
                    output.WriteLine("#" + idx + " " + cfg);
                }
                else
                {
                    for (int i = 0; i < set.Configurations.Count; i++)
                        output.WriteLine("#" + (i + 1) + " " + set.Configurations[i]);
                }
                return 0;
            }
            if (string.Equals(sub, "dot", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) { PrintModelUsage(output); return 1; }
                var set = ConfigurationSet.ReadConf(args[1]);
                string selector = args.Length >= 4 ? args[3] : "1";
                if (string.Equals(selector, "all", StringComparison.OrdinalIgnoreCase))
                {
                    var opt = DotOptions.Default;
                    opt.MaxConfigurations = 0;
                    File.WriteAllText(args[2], DotExporter.ToDot(set, opt), new UTF8Encoding(false));
                    output.WriteLine("DOT written to " + args[2] + " (" + set.Configurations.Count + " clusters)");
                }
                else
                {
                    int idx = int.Parse(selector, CultureInfo.InvariantCulture);
                    File.WriteAllText(args[2], DotExporter.ToDot(set.Configurations[idx - 1]), new UTF8Encoding(false));
                    output.WriteLine("DOT written to " + args[2] + " (configuration #" + idx + ")");
                }
                return 0;
            }
            if (string.Equals(sub, "image", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3) { PrintModelUsage(output); return 1; }
                var set = ConfigurationSet.ReadConf(args[1]);
                string selector = args.Length >= 4 ? args[3] : "1";
                string format = args.Length >= 5 ? args[4] : "png";
                string layout = args.Length >= 6 ? args[5] : "neato";
                var opt = DotOptions.Default;
                opt.Layout = layout;
                if (string.Equals(selector, "all", StringComparison.OrdinalIgnoreCase))
                {
                    var files = GraphvizRenderer.RenderAll(set, args[2], format, 0, opt);
                    output.WriteLine("Generated " + files.Count + " images in " + args[2]);
                }
                else
                {
                    int idx = int.Parse(selector, CultureInfo.InvariantCulture);
                    GraphvizRenderer.Render(set.Configurations[idx - 1], args[2], format, opt);
                    output.WriteLine("Image written to " + args[2] + " (configuration #" + idx + ")");
                }
                return 0;
            }

            PrintModelUsage(output);
            return 1;
        }

        private static void PrintModelUsage(TextWriter output)
        {
            output.WriteLine("model commands:");
            output.WriteLine("  model json   <conf> <json>                       convert unavoidable.conf to JSON");
            output.WriteLine("  model conf   <json> <conf>                       convert JSON back to conf format");
            output.WriteLine("  model info   <conf> [index]                      list/print configuration data");
            output.WriteLine("  model dot    <conf> <dot> [index|all]            export DOT (default: config 1)");
            output.WriteLine("  model image  <conf> <out> [index|all] [format] [layout]  render via Graphviz");
            output.WriteLine("               format: png|svg|pdf (default png); layout: neato|dot|fdp|circo|twopi|pos");
            output.WriteLine("               pos = use vertex coordinates decoded from unavoidable.conf (neato -n2)");
        }
    }
}
