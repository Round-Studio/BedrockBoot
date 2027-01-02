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

using System.Text.Json;
using BedrockBoot.MacOS.Models.Runtime;

namespace BedrockBoot.Account.Tests;

internal static partial class Program
{
    private static void AddLogTests(List<(string Name, Func<Task> Run)> tests)
    {
        tests.Add(("Session prefixes identify both the exact service and process", RunSync(TestLogPrefix)));
        tests.Add(("A/B log refusals and successes remain isolated when interleaved", RunSync(TestLogAccountIsolation)));
        tests.Add(("The most recent matching account session resets old failures", RunSync(TestLatestLogSession)));
        tests.Add(("Refusals and license successes use the latest event of the current session", RunSync(TestLogOutcomeOrder)));
        tests.Add(("Late lines from an old PID cannot change the current account session", RunSync(TestLogOldProcessIsolation)));
        tests.Add(("Unidentified legacy markers and events cannot select or clear an account", RunSync(TestLegacyLogMarkers)));
        tests.Add(("Log identity matching is exact and JSON-escaped", RunSync(TestEscapedLogIdentity)));
    }

    private static string Started(string service, int pid = 1) =>
        XodusAccountSelection.SessionLogPrefix(service, pid) + "[2027-01-02 12:00:00] xodus-service started";

    private static string LogLine(string service, string message, int pid = 1) =>
        XodusAccountSelection.SessionLogPrefix(service, pid) + message;

    private static void LogResult(bool expected, string service, params string[] lines) =>
        Equal(expected, XodusAccountSelection.LastSessionHadAuthRefusal(lines, service));

    private static void TestLogPrefix()
    {
        Equal("[service=\"test.bedrockboot.account.A\", pid=123] ", XodusAccountSelection.SessionLogPrefix(ServiceA, 123));
        Check(XodusAccountSelection.SessionLogPrefix(ServiceA, 1) != XodusAccountSelection.SessionLogPrefix(ServiceB, 1),
            "Different account services share a prefix.");
        Check(XodusAccountSelection.SessionLogPrefix(ServiceA, 1) != XodusAccountSelection.SessionLogPrefix(ServiceA, 2),
            "Different service processes share a prefix.");
    }

    private static void TestLogAccountIsolation()
    {
        string[] lines =
        [
            Started(ServiceA),
            LogLine(ServiceA, "refused the user's token"),
            Started(ServiceB, 2),
            LogLine(ServiceB, "Game license for Account B", 2),
            LogLine(ServiceA, "need signing in again")
        ];
        LogResult(true, ServiceA, lines);
        LogResult(false, ServiceB, lines);
        LogResult(false, "test.bedrockboot.account.unseen", lines);
        lines = lines.Concat(new[]
        {
            LogLine(ServiceB, "entry not found", 2),
            LogLine(ServiceA, "Game license for Account A")
        }).ToArray();
        LogResult(false, ServiceA, lines);
        LogResult(true, ServiceB, lines);
    }

    private static void TestLatestLogSession()
    {
        var failed = new[] { Started(ServiceA), LogLine(ServiceA, "refused the user's token") };
        LogResult(true, ServiceA, failed);
        LogResult(true, ServiceA, failed.Concat(new[] { Started(ServiceB, 2), LogLine(ServiceB, "Game license for B", 2) }).ToArray());
        LogResult(false, ServiceA, failed.Append(Started(ServiceA, 3)).ToArray());
        LogResult(false, ServiceA, failed.Concat(new[] { Started(ServiceA, 3), LogLine(ServiceA, "Game license for A", 3) }).ToArray());
        LogResult(true, ServiceA,
            Started(ServiceA), LogLine(ServiceA, "Game license for A"),
            Started(ServiceA, 3), LogLine(ServiceA, "need signing in again", 3));
    }

    private static void TestLogOutcomeOrder()
    {
        foreach (var refusal in new[] { "refused the user's token", "NEED SIGNING IN AGAIN", "Entry Not Found" })
        {
            LogResult(true, ServiceA, Started(ServiceA), LogLine(ServiceA, refusal));
            LogResult(false, ServiceA, Started(ServiceA), LogLine(ServiceA, refusal), LogLine(ServiceA, "Game license for synthetic A"));
            LogResult(true, ServiceA, Started(ServiceA), LogLine(ServiceA, "Game license for synthetic A"), LogLine(ServiceA, refusal));
        }
        LogResult(false, ServiceA, Started(ServiceA), LogLine(ServiceA, "unrelated diagnostic"));
    }

    private static void TestLogOldProcessIsolation()
    {
        LogResult(false, ServiceA,
            Started(ServiceA), LogLine(ServiceA, "refused the user's token"),
            Started(ServiceA, 2), LogLine(ServiceA, "Game license for A", 2),
            LogLine(ServiceA, "entry not found"));
        LogResult(true, ServiceA,
            Started(ServiceA), LogLine(ServiceA, "Game license for A"),
            Started(ServiceA, 2), LogLine(ServiceA, "refused the user's token", 2),
            LogLine(ServiceA, "Game license for stale A"));
        LogResult(false, ServiceA, Started(ServiceA, 2), LogLine(ServiceA, "refused the user's token", 99));
        LogResult(true, ServiceA,
            Started(ServiceA, 2), LogLine(ServiceA, "refused the user's token", 2),
            Started(ServiceB, 3), LogLine(ServiceB, "Game license for B", 3),
            LogLine(ServiceA, "Game license for stale A", 1));
    }

    private static void TestLegacyLogMarkers()
    {
        string[] legacy =
        [
            "[2027-01-02 12:00:00] xodus-service started (pid=1)",
            "refused the user's token",
            "[2027-01-02 12:01:00] xodus-service started (pid=2, service=\"test.bedrockboot.account.A\")",
            "need signing in again"
        ];
        LogResult(false, ServiceA, legacy);
        LogResult(false, ServiceB, legacy);
        LogResult(false, ServiceA, Array.Empty<string>());
        LogResult(false, ServiceA, LogLine(ServiceA, "entry not found")); // No identified session start.
        LogResult(true, ServiceA,
            Started(ServiceA), LogLine(ServiceA, "entry not found"),
            legacy[0], "Game license for unidentified account");
        LogResult(false, ServiceA,
            Started(ServiceA), LogLine(ServiceA, "Game license for A"),
            legacy[0], "refused the user's token");
        LogResult(false, ServiceA,
            "[service=\"test.bedrockboot.account.A\", pid=1 xodus-service started",
            LogLine(ServiceA, "entry not found"));
    }

    private static void TestEscapedLogIdentity()
    {
        const string escaped = "test.bedrockboot.account.\"quoted\\name]\n\u96ea";
        var expected = $"[service={JsonSerializer.Serialize(escaped)}, pid=9] ";
        Equal(expected, XodusAccountSelection.SessionLogPrefix(escaped, 9));
        var lines = new[] { Started(escaped, 9), LogLine(escaped, "entry not found", 9) };
        LogResult(true, escaped, lines);
        foreach (var other in new[] { ServiceA, escaped + ".other", escaped.ToUpperInvariant(), "test.bedrockboot.account." })
            LogResult(false, other, lines);

        LogResult(false, ServiceA, Started(ServiceA + ".other"), LogLine(ServiceA + ".other", "entry not found"));
        LogResult(false, ServiceA.ToLowerInvariant(), Started(ServiceA), LogLine(ServiceA, "entry not found"));
    }
}
