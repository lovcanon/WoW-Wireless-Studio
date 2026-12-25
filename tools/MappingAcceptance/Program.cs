using System.Diagnostics;
using System.Globalization;
using WoWWirelessStudio.Models;
using WoWWirelessStudio.Services.Native;

namespace WoWWirelessStudio.Tools.MappingAcceptance;

internal static class Program
{
    private static readonly object LogGate = new();
    private static readonly object RuntimeGate = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine(Options.Usage);
            return 2;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(Options.Usage);
            return 0;
        }

        var mappings = BuildMappings(options.Mappings);
        var runtime = new ButtonMappingRuntime(mappings);
        var sink = new SendInputOutputSink();
        using var shutdown = new ManualResetEventSlim(false);

        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Set();
        };
        Console.CancelKeyPress += cancelHandler;

        Log($"start mappings={DescribeMappings(mappings)} duration={options.DurationSeconds}s");
        foreach (ButtonMapping mapping in mappings)
        {
            Log($"map button={mapping.Index} passthrough={runtime.IsPassthrough(mapping.Index)}");
        }

        VendorHidButtonReader? vendorReader = null;
        try
        {
            vendorReader = VendorHidButtonReader.Open();
            vendorReader.StatesChanged += states => OnStates(runtime, sink, "mi02", states);
            vendorReader.Failed += exception =>
            {
                Log($"mi02 FAILED {exception.Message}; vendor buttons offline");
            };
            Log("mi02 reader opened");
        }
        catch (Exception exception)
        {
            Log($"mi02 reader unavailable: {exception.Message}; continuing with hook only");
        }

        LowLevelMouseHook? hook = null;
        try
        {
            hook = new LowLevelMouseHook(buttonIndex =>
            {
                lock (RuntimeGate)
                {
                    return !runtime.IsPassthrough(buttonIndex);
                }
            });
            hook.StateChanged += state => OnStates(
                runtime,
                sink,
                "hook",
                new[] { state });
            hook.Failed += exception => Log($"hook FAILED {exception.Message}");
            Log("WH_MOUSE_LL hook installed");
        }
        catch (Exception exception)
        {
            Log($"hook install failed: {exception.Message}");
            vendorReader?.Dispose();
            return 1;
        }

        bool timedOut = shutdown.Wait(
            TimeSpan.FromSeconds(options.DurationSeconds));
        Log(timedOut ? "shutdown requested (Ctrl+C)" : "duration elapsed");

        hook.Dispose();
        vendorReader?.Dispose();
        lock (RuntimeGate)
        {
            foreach (MappedInputAction action in runtime.InvalidateSession())
            {
                SendAction(sink, action, "invalidate");
            }
        }

        Console.CancelKeyPress -= cancelHandler;
        Log("exit");
        return 0;
    }

    private static void OnStates(
        ButtonMappingRuntime runtime,
        IOutputSink sink,
        string source,
        IReadOnlyList<ButtonState> states)
    {
        lock (RuntimeGate)
        {
            var changed = new List<ButtonState>();
            foreach (ButtonState state in states)
            {
                bool passthrough = runtime.IsPassthrough(state.ButtonIndex);
                Log($"state src={source} button={state.ButtonIndex} " +
                    $"{(state.IsDown ? "down" : "up")} " +
                    $"{(passthrough ? "passthrough" : "mapped")}");
                if (source == "hook" && passthrough)
                {
                    continue;
                }

                changed.Add(state);
            }

            if (changed.Count == 0)
            {
                return;
            }

            runtime.ApplyStates(changed);
            foreach (MappedInputAction action in runtime.DrainActions())
            {
                SendAction(sink, action, source);
            }
        }
    }

    private static void SendAction(
        IOutputSink sink,
        MappedInputAction action,
        string source)
    {
        Log($"action src={source} button={action.ButtonIndex} " +
            $"page={action.UsagePage} usage=0x{action.UsageId:X2} " +
            $"{(action.IsPress ? "press" : "release")}");
        try
        {
            sink.Send(action);
        }
        catch (Exception exception)
        {
            Log($"send FAILED {exception.Message}");
        }
    }

    private static List<ButtonMapping> BuildMappings(
        IReadOnlyDictionary<int, ButtonMapping> overrides)
    {
        var mappings = new List<ButtonMapping>();
        for (int index = 1; index <= 5; index++)
        {
            mappings.Add(overrides.TryGetValue(index, out ButtonMapping? custom)
                ? custom
                : new ButtonMapping(index, $"Button {index}", 1, (uint)index, true));
        }

        for (int index = 6; index <= 10; index++)
        {
            mappings.Add(overrides.TryGetValue(index, out ButtonMapping? custom)
                ? custom
                : new ButtonMapping(index, $"Button {index}", 7, (uint)(0x1D + index), true));
        }

        return mappings;
    }

    private static string DescribeMappings(IEnumerable<ButtonMapping> mappings) =>
        string.Join(" ", mappings.Select(mapping =>
            $"{mapping.Index}={(mapping.IsDisabled ? "disable" : mapping.IsKeySequence
                ? "seq:" + string.Join(",", mapping.KeySequence!.Select(usage => $"0x{usage:X2}"))
                : $"p{mapping.TargetUsagePage}:0x{mapping.TargetUsageId:X2}")}"));

    private static void Log(string message)
    {
        lock (LogGate)
        {
            Console.WriteLine(
                $"[{Clock.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture)}] {message}");
            Console.Out.Flush();
        }
    }

    private sealed class Options
    {
        public const string Usage =
            "Usage: MappingAcceptance.exe [--map <button>=<target>]... [--duration <seconds>]\n" +
            "  button: 1..10 (1..5 standard mouse via WH_MOUSE_LL, 6..10 vendor MI_02)\n" +
            "  target: key:0x04 (HID page 7 usage) | mouse:4 (page 1 usage 1..5)\n" +
            "          seq:0xE2,0x04 (page 7 sequence) | disable\n" +
            "  defaults: buttons 1..5 passthrough; buttons 6..10 -> digits 6..0 (0x23..0x27)\n" +
            "  duration: seconds before automatic exit (default 60); Ctrl+C exits early\n" +
            "  example: MappingAcceptance.exe --map 6=key:0x04 --map 7=disable --map 8=seq:0xE2,0x04 --duration 60";

        public Dictionary<int, ButtonMapping> Mappings { get; } = new();

        public int DurationSeconds { get; private set; } = 60;

        public bool ShowHelp { get; private set; }

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (int index = 0; index < args.Length; index++)
            {
                switch (args[index])
                {
                    case "--help":
                    case "-h":
                        options.ShowHelp = true;
                        return options;
                    case "--map":
                        index++;
                        if (index >= args.Length)
                        {
                            throw new ArgumentException("--map requires a value.");
                        }

                        ButtonMapping mapping = ParseMapping(args[index]);
                        options.Mappings[mapping.Index] = mapping;
                        break;
                    case "--duration":
                        index++;
                        if (index >= args.Length ||
                            !int.TryParse(args[index], out int seconds) ||
                            seconds < 1)
                        {
                            throw new ArgumentException(
                                "--duration requires a positive integer of seconds.");
                        }

                        options.DurationSeconds = seconds;
                        break;
                    default:
                        throw new ArgumentException($"Unknown argument '{args[index]}'.");
                }
            }

            return options;
        }

        private static ButtonMapping ParseMapping(string text)
        {
            int separator = text.IndexOf('=');
            if (separator <= 0 ||
                !int.TryParse(text[..separator], out int buttonIndex) ||
                buttonIndex is < 1 or > 10)
            {
                throw new ArgumentException(
                    $"Invalid --map '{text}': expected <button 1..10>=<target>.");
            }

            string target = text[(separator + 1)..];
            string name = $"Button {buttonIndex}";
            if (string.Equals(target, "disable", StringComparison.OrdinalIgnoreCase))
            {
                return new ButtonMapping(buttonIndex, name, 0, 0, false);
            }

            if (target.StartsWith("key:", StringComparison.OrdinalIgnoreCase))
            {
                uint usage = ParseUsage(target[4..]);
                return new ButtonMapping(buttonIndex, name, 7, usage, true);
            }

            if (target.StartsWith("mouse:", StringComparison.OrdinalIgnoreCase))
            {
                uint usage = ParseUsage(target[6..]);
                if (usage is < 1 or > 5)
                {
                    throw new ArgumentException(
                        $"Invalid mouse usage {usage} in '{text}': expected 1..5.");
                }

                return new ButtonMapping(buttonIndex, name, 1, usage, true);
            }

            if (target.StartsWith("seq:", StringComparison.OrdinalIgnoreCase))
            {
                uint[] usages = target[4..]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(ParseUsage)
                    .ToArray();
                if (usages.Length < 2)
                {
                    throw new ArgumentException(
                        $"Invalid sequence in '{text}': expected at least two usages.");
                }

                return new ButtonMapping(buttonIndex, name, 7, usages[0], true, usages);
            }

            throw new ArgumentException(
                $"Invalid target '{target}': expected key:, mouse:, seq: or disable.");
        }

        private static uint ParseUsage(string text)
        {
            string trimmed = text.Trim();
            bool hex = trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            string digits = hex ? trimmed[2..] : trimmed;
            if (!uint.TryParse(
                digits,
                hex ? NumberStyles.HexNumber : NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out uint usage) || usage == 0 || usage > 0xFF)
            {
                throw new ArgumentException($"Invalid HID usage '{text}'.");
            }

            return usage;
        }
    }
}
