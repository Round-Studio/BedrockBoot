/*
 * BedrockBoot - A launcher for Minecraft Bedrock Edition.
 * Copyright (C) 2025-2026 Round-Studio
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using BedrockBoot.Standard.Interface.Platform.Game;

namespace BedrockBoot.Account.Tests;

internal static partial class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.SequenceEqual(new[] { "--fake-xodus-service" }))
            return await FakeXodusService.RunAsync();
        if (args.Length != 0)
        {
            Console.Error.WriteLine("Unexpected arguments; only the owned fake service accepts an argument.");
            return 2;
        }

        var tests = new List<(string Name, Func<Task> Run)>
        {
            ("Explicit B resolves while the active/default profile stays A", RunSync(TestExplicitSelection)),
            ("An unmapped account cannot fall back to the active/default profile", RunSync(TestUnmappedAccount)),
            ("A unique same-name legacy candidate resolves without binding before XUID verification", RunSync(TestLegacyCandidate)),
            ("BUID binding takes priority over same-name legacy candidates", RunSync(TestBuidPriority)),
            ("Duplicate BUIDs are rejected without mutating the store", RunSync(TestDuplicateBuids)),
            ("Ambiguous same-name legacy candidates are rejected", RunSync(TestAmbiguousNames)),
            ("A keychain service shared by profiles is rejected", RunSync(TestSharedServices)),
            ("Empty or whitespace keychain services are rejected", RunSync(TestEmptyServices)),
            ("Missing BUIDs and already-bound same-name profiles are rejected", RunSync(TestMissingAndForeignBuids)),
            ("A service is reusable only for exactly the same nonempty identity", RunSync(TestServiceIdentity)),
            ("Xbox XUID matching rejects mismatches and either missing identity", RunSync(TestXboxIdentity))
        };
        AddLogTests(tests);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            tests.Add(("Real manager resolves strict account selection without rewriting the store or active A", RunSync(TestManagerProfileSelection)));
            tests.Add(("A legacy profile is backfilled only after matching XUID confirmation", RunSync(TestManagerLegacyConfirmation)));
            tests.Add(("Failed XUID or stale/ambiguous profile confirmation never writes the store", RunSync(TestManagerRejectsInvalidConfirmation)));
            tests.Add(("Confirmation records a verified XUID and preserves names for an absent gamertag", RunSync(TestManagerVerifiedConfirmation)));
            tests.Add(("Real manager rejects ambiguous or missing profiles without rewriting the store", RunSync(TestManagerRejectsInvalidProfiles)));
            tests.Add(("Real manager reads only fixture logs and respects the requested account", RunSync(TestManagerFixtureLogs)));
            tests.Add(("Explicit B reaches the fake service with B's environment while active A stays A", TestExplicitServiceEnvironmentAsync));
            tests.Add(("The same account reuses its fake process and TCP bridge", TestSameAccountReuseAsync));
            tests.Add(("Changing the future default does not stop explicit B until explicit A is requested", TestDefaultChangesPreserveRunningServiceAsync));
            tests.Add(("Switching A to B restarts the fake service and TCP still reaches B", TestAccountSwitchAsync));
            tests.Add(("Concurrent B startup and TCP requests share one fake process", TestConcurrentServiceStartAsync));
        }
        else
        {
            Console.WriteLine("SKIP 11 isolated manager groups (requires Unix sockets and a shell; no real service is used).");
        }

        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}\n{ex}");
            }
        }

        Console.WriteLine($"{tests.Count - failed}/{tests.Count} test groups passed.");
        return failed == 0 ? 0 : 1;
    }

    private static Func<Task> RunSync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected <{expected}>, got <{actual}>.");

    private static void RejectsProfile(Action action)
    {
        try
        {
            action();
        }
        catch (LaunchFailure failure)
        {
            Equal("XODUS_ACCOUNT_PROFILE_NOT_FOUND", failure.Code);
            Equal("Launch.Failure.XodusAccountProfile", failure.MessageKey);
            return;
        }
        throw new InvalidOperationException("An invalid account profile did not produce the expected user-facing launch failure.");
    }

    private static void Rejects(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new InvalidOperationException("An ambiguous, unmapped or mismatched identity was unexpectedly accepted.");
    }
}
