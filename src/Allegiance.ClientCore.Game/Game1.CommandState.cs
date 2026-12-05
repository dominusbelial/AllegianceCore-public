using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private int CommandRecipientColumn => _commandRecipientColumn;
    private int CommandWing => _commandWing;
    private short CommandVerb => _commandVerb;
    private void PlayCommandAccepted() => _sound?.PlayCommandAccepted();
    private void PlayOrderIssued() => _sound?.PlayAutopilotEngage();
    private bool CommandOrdersPaused => _skirmish?.Paused == true;
}
