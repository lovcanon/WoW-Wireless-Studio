internal static class LowLevelMappingTestsEntry
{
    private static int _failures;

    private static void Main()
    {
        LowLevelMappingTests.Run((condition, name) =>
        {
            if (condition)
            {
                Console.WriteLine($"PASS {name}");
                return;
            }

            _failures++;
            Console.WriteLine($"FAIL {name}");
        });

        Console.WriteLine(_failures == 0
            ? "All low-level mapping checks passed."
            : $"{_failures} low-level mapping check(s) failed.");
        Environment.ExitCode = _failures == 0 ? 0 : 1;
    }
}
