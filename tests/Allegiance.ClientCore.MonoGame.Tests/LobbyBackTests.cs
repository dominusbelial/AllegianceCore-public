using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Allegiance.ClientCore.MonoGame;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class LobbyBackTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static FieldInfo Field(string name) => typeof(Game1).GetField(name, Hidden)!;

    [Fact]
    public void Escape_closes_the_browsers_popups_first_and_then_goes_back_to_the_main_menu()
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        var state = Field("_state");
        var lobby = Enum.Parse(state.FieldType, "Lobby");
        state.SetValue(game, lobby);
        Field("_introLoaded").SetValue(game, true);
        Field("_findBuffer").SetValue(game, new StringBuilder("some pilot"));
        Field("_findPlayerActive").SetValue(game, true);
        Field("_detailsActive").SetValue(game, true);
        Field("_lobbyError").SetValue(game, "You left the mission.");
        bool Back() => (bool)typeof(Game1).GetMethod("BackFromLobby", Hidden)!.Invoke(game, null)!;

        Assert.True(Back());
        Assert.False((bool)Field("_findPlayerActive").GetValue(game)!);
        Assert.True(Back());
        Assert.False((bool)Field("_detailsActive").GetValue(game)!);
        Assert.Equal(lobby, state.GetValue(game));
        Assert.True(Back());
        Assert.Equal("Intro", state.GetValue(game)!.ToString());
        Assert.Equal("Main", Field("_introView").GetValue(game)!.ToString());
        Assert.Null(Field("_lobbyError").GetValue(game));
        Assert.True((bool)Field("_iEsc").GetValue(game)!);       // the same key press does nothing more
    }
}
