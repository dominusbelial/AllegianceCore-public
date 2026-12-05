using Allegiance.Server;
using Xunit;

namespace Allegiance.Core.Tests;

public sealed class RSH17ConfigTests
{
    [Fact]
    public void Shared_entry_grammar_preserves_config_empty_equals_and_both_value_forms()
    {
        Assert.True(ServerConfigArguments.TryParse(
            ["--config=first.json", "--config=", "--art", "fixture/art", "--ups=30", "--future=x"],
            out var path, out var overrides, out var error));
        Assert.Null(error);
        Assert.Equal("first.json", path);
        Assert.Equal(new[] { ("art", "fixture/art"), ("ups", "30"), ("future", "x") }, overrides);
        var config = new ServerConfig();
        Assert.Equal(2, ServerConfigLoader.ApplyCli(config, overrides));
        Assert.Equal("fixture/art", config.ArtPath);
        Assert.Equal(30, config.UpdatesPerSecond);
    }

    [Theory]
    [InlineData("--config", "--config needs a path")]
    [InlineData("--port", "--port needs a value")]
    [InlineData("positional", "unexpected positional argument 'positional'")]
    public void Entry_errors_are_the_production_error_text(string arg, string expected)
    {
        Assert.False(ServerConfigArguments.TryParse([arg], out _, out _, out var error));
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(2, 1, 1)]
    [InlineData(8, 3, 5)]
    [InlineData(16, 4, 12)]
    public void Injected_cpu_uses_real_pool_sizing_and_env_still_beats_cli(int cpus, int reserve, int workers)
    {
        var config = new ServerConfig();
        ServerConfigLoader.ApplyCli(config, [("host-profile", "dedicated"), ("expected-players", "20")]);
        var sizing = PoolSizingResolver.ResolveConfig(config, key => key switch
        {
            "ALLEGIANCE_HOST_PROFILE" => "shared",
            "ALLEGIANCE_EXPECTED_PLAYERS" => "200",
            _ => null,
        }, cpus);
        Assert.Equal(cpus, sizing.Cores);
        Assert.Equal(200, sizing.Players);
        Assert.Equal(HostProfile.Shared, sizing.Profile);
        Assert.Equal(reserve, sizing.ReservedCores);
        Assert.Equal(workers, sizing.TransportWorkers);
        Assert.Equal("dedicated", config.HostProfile);
        Assert.Equal(20, config.ExpectedPlayers);
    }
}
