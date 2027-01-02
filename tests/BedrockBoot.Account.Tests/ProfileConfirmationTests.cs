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

using BedrockBoot.MacOS.Models.Runtime;

namespace BedrockBoot.Account.Tests;

internal static partial class Program
{
    private const string XuidA = "1234567890123456";
    private const string XuidB = "2234567890123456";

    private static void TestManagerLegacyConfirmation()
    {
        using var fixture = new ManagerFixture();
        foreach (var unbound in new string?[] { null, "" })
        {
            XodusServiceManager.SaveProfiles(Store(
                Profile("a", "Account A", BuidA, ServiceA),
                Profile("legacy-b", "aCcOuNt B", unbound, ServiceB)));
            var before = File.ReadAllText(fixture.ProfilesPath);
            var candidate = XodusServiceManager.GetProfileForAccount(BuidB, "Account B");
            Equal("legacy-b", candidate.Id);
            Equal(unbound, candidate.BoundBuid);
            Equal<string?>(null, candidate.VerifiedXuid);
            Equal(before, File.ReadAllText(fixture.ProfilesPath));

            XodusServiceManager.ConfirmProfileForAccount(candidate.Id, BuidB, "Account B", XuidB, XuidB);
            var saved = XodusServiceManager.LoadProfiles();
            var confirmed = saved.Profiles.Single(p => p.Id == candidate.Id);
            Equal(BuidB, confirmed.BoundBuid);
            Equal(XuidB, confirmed.VerifiedXuid);
            Equal("Account B", confirmed.Name);
            Equal(ServiceB, confirmed.KeychainService);
            Equal("a", saved.ActiveProfileId);
            Equal(BuidA, saved.Profiles[0].BoundBuid);
            Equal<string?>(null, saved.Profiles[0].VerifiedXuid);
            Equal("legacy-b", XodusServiceManager.GetProfileForAccount(BuidB, null).Id);
            var once = File.ReadAllText(fixture.ProfilesPath);
            XodusServiceManager.ConfirmProfileForAccount(candidate.Id, BuidB, "Account B", XuidB, XuidB);
            Equal(once, File.ReadAllText(fixture.ProfilesPath));
        }
        Equal(0, fixture.StartCount);
    }

    private static void TestManagerRejectsInvalidConfirmation()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(Store(
            Profile("a", "Account A", BuidA, ServiceA),
            Profile("legacy-b", "Account B", null, ServiceB)));
        foreach (var (expected, actual) in new (string?, string?)[]
                 {
                     (XuidB, XuidA), (null, XuidB), ("", XuidB), (" \t", XuidB),
                     (XuidB, null), (XuidB, ""), (XuidB, "\r\n"), (null, null)
                 })
            RejectsConfirmationWithoutWriting(fixture, "legacy-b", BuidB, "Account B", expected, actual!);

        RejectsConfirmationWithoutWriting(fixture, "a", BuidB, "Account B", XuidB, XuidB);
        RejectsConfirmationWithoutWriting(fixture, "missing", BuidB, "Account B", XuidB, XuidB);
        RejectsConfirmationWithoutWriting(fixture, "legacy-b", "", "Account B", XuidB, XuidB);
        RejectsConfirmationWithoutWriting(fixture, "legacy-b", BuidB, null, XuidB, XuidB, profileFailure: true);

        // Re-resolve at confirmation time: a previously selected candidate may have changed.
        XodusProfilesStore[] invalidStores =
        [
            Store(Profile("a", "Account A", BuidA, ServiceA)),
            Store(Profile("a", "Account A", BuidA, ServiceA),
                Profile("legacy-b", "Account B", BuidB, ServiceB), Profile("other", "Other", BuidB, "test.duplicate.buid")),
            Store(Profile("a", "Account A", BuidA, ServiceA),
                Profile("legacy-b", "Account B", null, ServiceB), Profile("other", "ACCOUNT B", "", "test.duplicate.name")),
            Store(Profile("a", "Account A", BuidA, ServiceA), Profile("legacy-b", "Account B", null, ServiceA)),
            Store(Profile("a", "Account A", BuidA, ServiceA), Profile("legacy-b", "Account B", null, "")),
            Store(Profile("a", "Account A", BuidA, ServiceA), Profile("legacy-b", "Account B", "another-buid", ServiceB))
        ];
        foreach (var store in invalidStores)
        {
            XodusServiceManager.SaveProfiles(store);
            RejectsConfirmationWithoutWriting(fixture, "legacy-b", BuidB, "Account B", XuidB, XuidB, profileFailure: true);
        }
        XodusServiceManager.SaveProfiles(Store(
            Profile("a", "Account A", BuidA, ServiceA), Profile("replacement-b", "Account B", BuidB, ServiceB)));
        RejectsConfirmationWithoutWriting(fixture, "legacy-b", BuidB, "Account B", XuidB, XuidB);
        Equal(0, fixture.StartCount);
    }

    private static void TestManagerVerifiedConfirmation()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        XodusServiceManager.ConfirmProfileForAccount("b", BuidB, "Account B renamed", XuidB, XuidB);
        var confirmed = XodusServiceManager.GetProfileForAccount(BuidB, null);
        Equal("Account B renamed", confirmed.Name);
        Equal(XuidB, confirmed.VerifiedXuid);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
        foreach (var absentGamertag in new string?[] { null, "", " \t" })
        {
            XodusServiceManager.ConfirmProfileForAccount("b", BuidB, absentGamertag, XuidB, XuidB);
            var after = XodusServiceManager.GetProfileForAccount(BuidB, null);
            Equal("Account B renamed", after.Name);
            Equal(XuidB, after.VerifiedXuid);
            Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
        }
        RejectsConfirmationWithoutWriting(fixture, "b", BuidB, "Must not rename", XuidB, XuidA);
        Equal(XuidB, XodusServiceManager.GetProfileForAccount(BuidB, null).VerifiedXuid);
        Equal(0, fixture.StartCount);
    }

    private static void RejectsConfirmationWithoutWriting(
        ManagerFixture fixture, string id, string buid, string? gamertag, string? expected, string actual,
        bool profileFailure = false)
    {
        var before = File.ReadAllText(fixture.ProfilesPath);
        if (profileFailure)
            RejectsProfile(() => XodusServiceManager.ConfirmProfileForAccount(id, buid, gamertag, expected, actual));
        else
            Rejects(() => XodusServiceManager.ConfirmProfileForAccount(id, buid, gamertag, expected, actual));
        Equal(before, File.ReadAllText(fixture.ProfilesPath));
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
    }

    private static async Task TestDefaultChangesPreserveRunningServiceAsync()
    {
        using var fixture = new ManagerFixture();
        XodusServiceManager.SaveProfiles(AccountsAB());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = await XodusServiceManager.EnsureTcpEndpointAsync(token: timeout.Token, keychainService: ServiceB);
        var first = await QueryIdentityAsync(endpoint!);
        AssertIdentity(first, ServiceB);
        using var ownedB = System.Diagnostics.Process.GetProcessById(first.ProcessId);

        var changes = new (string ActiveId, Action Change)[]
        {
            ("b", () => XodusServiceManager.SetActiveProfile("b")),
            ("a", () => XodusServiceManager.SetActiveProfile("a")),
            ("b", () => XodusServiceManager.SetActiveProfileByBuid(BuidB, "Account B")),
            ("a", () => XodusServiceManager.SetActiveProfileByBuid(BuidA, "Account A")),
            ("b", () => XodusServiceManager.BindProfileToBuid("b", BuidB, "Account B", XuidB)),
            ("a", () => XodusServiceManager.BindProfileToBuid("a", BuidA, "Account A", XuidA))
        };
        foreach (var (activeId, change) in changes)
        {
            change();
            Equal(activeId, XodusServiceManager.LoadProfiles().ActiveProfileId);
            Check(!ownedB.HasExited, "Changing the future default stopped the explicitly running B service.");
            var identity = await QueryIdentityAsync(endpoint!);
            AssertIdentity(identity, ServiceB);
            Equal(first.ProcessId, identity.ProcessId);
            Equal(first.ProcessId, (await QueryIdentityAsync(MacrockPaths.ManagedXodusSocket)).ProcessId);
            Equal(1, fixture.StartCount);
        }
        Equal(XuidB, XodusServiceManager.GetProfileForAccount(BuidB, null).VerifiedXuid);
        Equal(XuidA, XodusServiceManager.GetProfileForAccount(BuidA, null).VerifiedXuid);
        var socketA = await XodusServiceManager.EnsureRunningAsync(token: timeout.Token, keychainService: ServiceA);
        var second = await QueryIdentityAsync(socketA!);
        AssertIdentity(second, ServiceA);
        Check(first.ProcessId != second.ProcessId && ownedB.HasExited, "An explicit request for A did not replace B.");
        Equal(2, fixture.StartCount);
        Equal("a", XodusServiceManager.LoadProfiles().ActiveProfileId);
    }
}
