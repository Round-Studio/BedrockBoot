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
    private const string ServiceA = "test.bedrockboot.account.A";
    private const string ServiceB = "test.bedrockboot.account.B";
    private const string BuidA = "synthetic-buid-A";
    private const string BuidB = "synthetic-buid-B";

    private static XodusAccountProfile Profile(string id, string name, string? buid, string service) => new()
    {
        Id = id,
        Name = name,
        BoundBuid = buid,
        KeychainService = service
    };

    private static XodusProfilesStore Store(params XodusAccountProfile[] profiles) => new()
    {
        ActiveProfileId = profiles[0].Id,
        Profiles = profiles.ToList()
    };

    private static XodusProfilesStore AccountsAB() => Store(
        Profile("a", "Account A", BuidA, ServiceA),
        Profile("b", "Account B", BuidB, ServiceB));

    private static void TestExplicitSelection()
    {
        var store = AccountsAB();
        var before = JsonSerializer.Serialize(store);
        var selected = XodusAccountSelection.ResolveProfile(store, BuidB, "Account B renamed");
        Check(ReferenceEquals(store.Profiles[1], selected), "Explicit B did not resolve to B's profile.");
        Equal(ServiceB, selected.KeychainService);
        Equal(BuidB, selected.BoundBuid);
        Equal("Account B", selected.Name);
        Equal("a", store.ActiveProfileId);
        Equal(before, JsonSerializer.Serialize(store));
        Equal(ServiceA, store.Profiles.Single(p => p.Id == store.ActiveProfileId).KeychainService);
    }

    private static void TestUnmappedAccount()
    {
        var store = Store(Profile("a", "Account A", BuidA, ServiceA));
        RejectsResolutionWithoutMutation(store, BuidB, "Account B");
        RejectsResolutionWithoutMutation(store, BuidB, null);
        RejectsResolutionWithoutMutation(store, BuidB, "");
        RejectsResolutionWithoutMutation(store, BuidA.ToLowerInvariant(), null);
    }

    private static void TestLegacyCandidate()
    {
        foreach (var unbound in new string?[] { null, "" })
        {
            var store = Store(
                Profile("a", "Account A", BuidA, ServiceA),
                Profile("legacy-b", "aCcOuNt B", unbound, ServiceB));
            var before = JsonSerializer.Serialize(store);
            var selected = XodusAccountSelection.ResolveProfile(store, BuidB, "Account B");
            Equal("legacy-b", selected.Id);
            Equal(unbound, selected.BoundBuid);
            Equal<string?>(null, selected.VerifiedXuid);
            Equal("aCcOuNt B", selected.Name);
            Equal("a", store.ActiveProfileId);
            Equal(before, JsonSerializer.Serialize(store));
            RejectsResolutionWithoutMutation(store, BuidB, null);
        }
    }

    private static void TestBuidPriority()
    {
        var store = Store(
            Profile("a", "Account A", BuidA, ServiceA),
            Profile("bound-b", "Old B name", BuidB, ServiceB),
            Profile("legacy-1", "Account B", null, "test.legacy.1"),
            Profile("legacy-2", "ACCOUNT B", "", "test.legacy.2"));
        var before = JsonSerializer.Serialize(store);
        var selected = XodusAccountSelection.ResolveProfile(store, BuidB, "Account B");
        Equal("bound-b", selected.Id);
        Equal("Old B name", selected.Name);
        Equal(before, JsonSerializer.Serialize(store));
        Equal<string?>(null, store.Profiles[2].BoundBuid);
        Equal("", store.Profiles[3].BoundBuid);
        Equal("a", store.ActiveProfileId);
    }

    private static void TestDuplicateBuids()
    {
        var store = Store(
            Profile("a", "Account A", BuidA, ServiceA),
            Profile("b1", "Account B", BuidB, ServiceB),
            Profile("b2", "Other name", BuidB, "test.duplicate.buid"));
        RejectsResolutionWithoutMutation(store, BuidB, "Account B");
        RejectsResolutionWithoutMutation(store, BuidB, null);
    }

    private static void TestAmbiguousNames()
    {
        var store = Store(
            Profile("a", "Account A", BuidA, ServiceA),
            Profile("b1", "Account B", null, ServiceB),
            Profile("b2", "aCcOuNt B", "", "test.duplicate.name"));
        RejectsResolutionWithoutMutation(store, BuidB, "ACCOUNT B");
    }

    private static void TestSharedServices()
    {
        foreach (var boundB in new string?[] { BuidB, null })
        {
            var store = Store(
                Profile("a", "Account A", BuidA, ServiceA),
                Profile("b", "Account B", boundB, ServiceA));
            RejectsResolutionWithoutMutation(store, BuidB, "Account B");
            RejectsResolutionWithoutMutation(store, BuidA, "Account A");
        }
    }

    private static void TestEmptyServices()
    {
        foreach (var service in new[] { null!, "", " ", "\t\r\n" })
        foreach (var boundB in new string?[] { BuidB, null })
        {
            var store = Store(
                Profile("a", "Account A", BuidA, ServiceA),
                Profile("b", "Account B", boundB, service));
            RejectsResolutionWithoutMutation(store, BuidB, "Account B");
        }
    }

    private static void TestMissingAndForeignBuids()
    {
        foreach (var buid in new[] { null!, "", " ", "\t\n" })
            RejectsResolutionWithoutMutation(AccountsAB(), buid, "Account B");

        // A matching display name must not steal credentials already bound to another account.
        RejectsResolutionWithoutMutation(
            Store(Profile("a", "Account B", BuidA, ServiceA)), BuidB, "Account B");
        RejectsResolutionWithoutMutation(new XodusProfilesStore(), BuidB, "Account B");
    }

    private static void RejectsResolutionWithoutMutation(XodusProfilesStore store, string buid, string? gamertag)
    {
        var before = JsonSerializer.Serialize(store);
        if (string.IsNullOrWhiteSpace(buid))
            Rejects(() => XodusAccountSelection.ResolveProfile(store, buid, gamertag));
        else
            RejectsProfile(() => XodusAccountSelection.ResolveProfile(store, buid, gamertag));
        Equal(before, JsonSerializer.Serialize(store));
    }

    private static void TestServiceIdentity()
    {
        var services = new string?[] { null, "", " ", "\t", ServiceA, ServiceB, ServiceA.ToLowerInvariant(), ServiceA + " " };
        foreach (var running in services)
        foreach (var requested in services)
        {
            var expected = !string.IsNullOrWhiteSpace(running) &&
                           !string.IsNullOrWhiteSpace(requested) &&
                           string.Equals(running, requested, StringComparison.Ordinal);
            Equal(expected, XodusAccountSelection.CanReuseService(running, requested!));
        }
    }

    private static void TestXboxIdentity()
    {
        var identities = new string?[] { null, "", " ", "\t\r\n", "1234567890123456", "2234567890123456", "01234567890123456" };
        foreach (var expected in identities)
        foreach (var actual in identities)
        {
            if (!string.IsNullOrWhiteSpace(expected) && string.Equals(expected, actual, StringComparison.Ordinal))
                XodusAccountSelection.EnsureMatchingXboxAccount(expected, actual);
            else
                Rejects(() => XodusAccountSelection.EnsureMatchingXboxAccount(expected, actual));
        }
    }
}
