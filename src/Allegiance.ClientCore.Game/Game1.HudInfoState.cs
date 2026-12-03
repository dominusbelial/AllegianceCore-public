namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private FlightInfoOptions InfoOptions => new(
        _state == ClientState.Flying, _directorActive, LocalSpectating,
        _selectedCargoMount, _boosterToggled, _inventorySelection, _turretFiring);
    private static bool HudInfoTraining => Allegiance.ClientCore.Training.TrainingController.IsTraining;
}
