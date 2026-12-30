using System.Diagnostics;

namespace Rubidum.Tests;

/// <summary>On the real keyboard. Whatever is written is put back; nothing of it outlives the keyboard's power anyway.</summary>
internal static class DeviceTests
{
    public static async Task<int> RunAsync()
    {
        var driver = new AulaF75LiteDriver();
        var devices = Hid.List(driver.DeviceIds);
        foreach (var d in devices)
        {
            Console.WriteLine($"{d.VendorId:x4}:{d.ProductId:x4} {d.UsagePage:x4}/{d.Usage:x4} \"{d.Product}\" -> {driver.Match(d)}");
        }
        if (devices.Find(d => driver.Match(d) == MatchResult.Yes) is not { } device)
        {
            Console.WriteLine("no keyboard on the cable");
            return 1;
        }
        await using var c = await driver.ConnectAsync(Hid.Open(device), default);
        Console.WriteLine($"{c.Info.Name}, {c.Info.Firmware}, keys down: {(await c.ReadKeysAsync(default)).Count}, state: {await c.ReadStateAsync(default)}");

        var plain = driver.Compile(new Profile());
        var changed = new Profile();
        changed.Set(driver.Model, 0, "2,14", new KeyAction(0x4E)); // Page Up <-> Page Down
        changed.Set(driver.Model, 0, "3,14", new KeyAction(0x4B));
        await Time("untouched profile", () => c.WriteAsync(plain, default));
        await Time("two keys changed", () => c.WriteAsync(driver.Compile(changed), default));
        await Time("and back", () => c.WriteAsync(plain, default));
        await Time("nothing to do", () => c.WriteAsync(plain, default));
        await Time("switch check on", () => c.WriteAsync(driver.CompileSwitchCheck(new Profile()), default));
        await Time("and off", () => c.WriteAsync(plain, default));
        await Time("100 state reads", async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                await c.ReadStateAsync(default);
            }
        });
        Console.WriteLine("device ok");
        return 0;
    }

    private static async Task Time(string what, Func<Task> body)
    {
        var start = Stopwatch.GetTimestamp();
        await body();
        Console.WriteLine($"{what}: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms");
    }
}
