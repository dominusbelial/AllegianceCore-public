using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public enum CommandBarPart : byte { None, Recipient, Verb, Wing }

/// <summary>One button of the command bar: its bar and its column.</summary>
public readonly record struct CommandBarButton(CommandBarPart Part, int Column);

/// <summary>
/// CB1 — which row of a command-bar sheet shows. A sheet holds one row per face, in the order
/// of the face bits (engine/button.h:79-98; <c>GetFaceIndex</c>, engine/button.cpp:190-209).
/// The two button bars are <c>ButtonNormal</c>: up, down, inside, disabled
/// (dialog.mdl:42,45). The wing combo has up and inside only (effect/combopane.cpp:78-82).
/// </summary>
public static class CommandBarButtons
{
    public const int Up = 0, Down = 1, Inside = 2, Disabled = 3;
    public const int WingUp = 0, WingInside = 1;

    /// <summary>Native <c>ImageButtonFacePane::Paint</c> for a <c>ButtonNormal</c> sheet
    /// (engine/button.cpp:244-300). There is no checked row, so a selected button borrows Down
    /// at rest (:287), Inside under the mouse (:268-279) and Up while pressed (:250-251).</summary>
    public static int Face(bool enabled, bool down, bool inside, bool selected) =>
        !enabled ? Disabled
        : down ? (selected ? Up : Down)
        : inside ? Inside
        : selected ? Down : Up;

    public static Rectangle RecipientSource(int column, int face) =>
        Cell(CommandBarLayout.RecipientColumns, column, face, CommandBarLayout.RecipientsHeight);

    public static Rectangle VerbSource(int column, int face) =>
        Cell(CommandBarLayout.VerbColumns, column, face, CommandBarLayout.VerbsHeight);

    public static Rectangle WingSource(int face) =>
        new(0, face * CommandBarLayout.WingHeight, CommandBarLayout.WingWidth, CommandBarLayout.WingHeight);

    private static Rectangle Cell(int[] columns, int column, int face, int height)
    {
        int left = column == 0 ? 0 : columns[column - 1];
        return new(left, face * height, columns[column] - left, height);
    }

    /// <summary>Every verb, for a ship whose pilot type the client does not know: the server
    /// still refuses an order that is not legal.</summary>
    public const int AllVerbs = 0x3FE;

    /// <summary>The verbs a pilot type accepts, one bit per CommandID: native
    /// <c>IshipIGC::LegalCommand(cid)</c> (Igc/shipIGC.h:1559-1602). A builder that is drilling
    /// or building accepts none (:1582); the client is not told that state.</summary>
    public static int LegalVerbs(byte pilotType) => pilotType switch
    {
        Ship.PilotTypeMiner => Bits(OrderChange.CidGoto, OrderChange.CidJoin, OrderChange.CidMine),
        Ship.PilotTypeWingman => Bits(OrderChange.CidGoto, OrderChange.CidAttack, OrderChange.CidPickup, OrderChange.CidRepair),
        Ship.PilotTypeLayer or Ship.PilotTypeBuilder => Bits(OrderChange.CidGoto, OrderChange.CidJoin, OrderChange.CidBuild),
        Ship.PilotTypeCarrier => Bits(OrderChange.CidGoto, OrderChange.CidJoin),
        PlayerInfo.PilotTypePlayer or PlayerInfo.PilotTypePlayer + 1 => AllVerbs & ~Bits(OrderChange.CidMine, OrderChange.CidBuild),
        _ => AllVerbs,
    };

    private static int Bits(params ReadOnlySpan<short> ids)
    {
        int bits = 0;
        foreach (short id in ids) bits |= 1 << id;
        return bits;
    }
}
