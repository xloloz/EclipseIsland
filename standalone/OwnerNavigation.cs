using System;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

internal static class OwnerNavigation
{
    internal const string CenterUrl = "https://eclipse-owner.monzterrocks.workers.dev/";

    // A server-issued visibility hint, never a substitute for Cloudflare Access.
    internal static bool FromVerifiedResponse(JsonElement root, long expiry, long now) =>
        expiry > now && root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True &&
        root.TryGetProperty("ownerAccess", out var owner) && owner.ValueKind == JsonValueKind.True;

    internal static bool CanShow(bool granted, bool offline, long expiry, long now)
        => granted && !offline && expiry > now;

    internal static void Apply(Button navigation, bool allowed, bool ownerSelected, Action returnToGeneral)
    {
        navigation.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
        navigation.IsEnabled = allowed;
        if (!allowed && ownerSelected) returnToGeneral();
    }

    internal static string SelfTest()
    {
        const long now = 1000, expiry = 2000;
        bool Parse(string json, long end = expiry)
        {
            using var doc = JsonDocument.Parse(json);
            return FromVerifiedResponse(doc.RootElement, end, now);
        }

        if (!Parse("{\"active\":true,\"ownerAccess\":true}") ||
            Parse("{\"active\":true,\"username\":\"xloloz\"}") ||
            Parse("{\"active\":true,\"ownerAccess\":false}") ||
            Parse("{\"active\":true,\"ownerAccess\":\"true\"}") ||
            Parse("{\"active\":false,\"ownerAccess\":true}") ||
            Parse("{\"active\":true,\"ownerAccess\":true}", now) ||
            Parse("null") ||
            !CanShow(true, false, expiry, now) ||
            CanShow(false, false, expiry, now) ||
            CanShow(true, true, expiry, now) ||
            CanShow(true, false, now, now))
            throw new InvalidOperationException("Owner authorization policy regression");

        var button = new Button();
        bool returned = false;
        Apply(button, false, false, () => returned = true);
        if (button.Visibility != Visibility.Collapsed || button.IsEnabled || returned)
            throw new InvalidOperationException("Regular-user navigation regression");
        Apply(button, true, false, () => returned = true);
        if (button.Visibility != Visibility.Visible || !button.IsEnabled || returned)
            throw new InvalidOperationException("Owner navigation regression");
        Apply(button, false, true, () => returned = true);
        if (button.Visibility != Visibility.Collapsed || button.IsEnabled || !returned)
            throw new InvalidOperationException("Owner revocation navigation regression");
        return "PASS: explicit online owner entitlement, missing/spoofed claims, offline/expiry denial, WPF navigation visibility and deselection.";
    }
}
