using Localization.DiscordBot.Formatting;
using Localization.DiscordBot.Services;
using Localization.Manager.Voting;

namespace Localization.DiscordBot.Tests;

public class IconTests
{
    private static string TempRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "ss14loc-icons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Write(string root, string relative, string content)
    {
        string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [Fact]
    public void Poll_embed_with_icon_sets_image_url()
    {
        var (engine, poll) = Polls.Create();
        var result = engine.Evaluate(poll);

        Discord.Embed without = PollEmbeds.Build(poll, result);
        Discord.Embed with = PollEmbeds.Build(poll, result, "attachment://icon.png");

        Assert.True(string.IsNullOrEmpty(without.Image?.Url));
        Assert.Equal("attachment://icon.png", with.Image?.Url);
    }

    [Fact]
    public void Png_scaler_upscales_small_png_and_keeps_other_bytes()
    {
        // 1×1 RGBA PNG
        byte[] onePixel = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

        byte[] scaled = PngIconScaler.Upscale(onePixel, 64);

        Assert.NotSame(onePixel, scaled);
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, scaled[..8]);
        Assert.Equal(64, (scaled[16] << 24) | (scaled[17] << 16) | (scaled[18] << 8) | scaled[19]);
        Assert.Equal(64, (scaled[20] << 24) | (scaled[21] << 16) | (scaled[22] << 8) | scaled[23]);
        Assert.Equal(new byte[] { 1, 2, 3 }, PngIconScaler.Upscale(new byte[] { 1, 2, 3 }, 64));
    }

    [Fact]
    public void Png_scaler_handles_indexed_4bit_png()
    {
        // 2×2, 4-bit indexed palette PNG
        byte[] indexed = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACBAMAAACAmBAXAAAACVBMVEX/AAAA/wAAAP8tSs2KAAAADElEQVR4nGNgZFAAAAAnACJCUho2AAAAAElFTkSuQmCC");

        byte[] scaled = PngIconScaler.Upscale(indexed, 256);

        Assert.Equal(256, (scaled[16] << 24) | (scaled[17] << 16) | (scaled[18] << 8) | scaled[19]);
        Assert.Equal(256, (scaled[20] << 24) | (scaled[21] << 16) | (scaled[22] << 8) | scaled[23]);
    }

    [Fact]
    public void Icon_provider_returns_png_bytes_and_ignores_unknown_entries()
    {
        string root = TempRoot();
        try
        {
            Write(root, "Resources/Prototypes/t.yml", """
                - type: entity
                  id: Wirecutter
                  name: wirecutter
                  components:
                  - type: Sprite
                    sprite: Objects/Tools/wirecutters.rsi
                    state: cutters
                """);
            Write(root, "Resources/Textures/Objects/Tools/wirecutters.rsi/meta.json",
                "{ \"version\": 1, \"states\": [ { \"name\": \"cutters\" } ] }");
            Write(root, "Resources/Textures/Objects/Tools/wirecutters.rsi/cutters.png", "png-bytes");
            Write(root, "Resources/Prototypes/seeds.yml", """
                - type: entity
                  id: SeedBase
                  abstract: true
                  components:
                  - type: Sprite
                    sprite: Objects/Specific/Hydroponics/seeds.rsi
                    layers:
                    - state: seed
                - type: entity
                  parent: SeedBase
                  id: HolymelonSeeds
                  components:
                  - type: Sprite
                    sprite: Objects/Specific/Hydroponics/holymelon.rsi
                - type: seed
                  id: holymelon
                  name: seeds-holymelon-name
                  displayName: seeds-holymelon-display-name
                  packetPrototype: HolymelonSeeds
                """);
            Write(root, "Resources/Textures/Objects/Specific/Hydroponics/holymelon.rsi/meta.json",
                "{ \"version\": 1, \"states\": [ { \"name\": \"seed\" } ] }");
            Write(root, "Resources/Textures/Objects/Specific/Hydroponics/holymelon.rsi/seed.png", "seed-png-bytes");

            var provider = new EntryIconProvider(root);
            EntryIcon? icon = provider.Get("Message:ent-Wirecutter");
            EntryIcon? desc = provider.Get("MessageAttribute:ent-Wirecutter:desc");
            EntryIcon? seed = provider.Get("Message:seeds-holymelon-name");

            Assert.NotNull(icon);
            Assert.Equal("icon.png", icon!.FileName);
            Assert.Equal("png-bytes", System.Text.Encoding.UTF8.GetString(icon.Bytes));
            Assert.Equal("icon.png", desc!.FileName);
            Assert.NotNull(seed);
            Assert.Equal("seed-png-bytes", System.Text.Encoding.UTF8.GetString(seed!.Bytes));
            Assert.Null(provider.Get("Message:ent-Unknown"));
            Assert.Null(provider.Get("Message:seeds-unknown-name"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Icon_provider_without_path_is_disabled_and_does_not_throw()
    {
        var provider = new EntryIconProvider(null);

        Assert.False(provider.IsConfigured);
        Assert.Null(provider.Get("Message:ent-Wirecutter"));
    }
}
