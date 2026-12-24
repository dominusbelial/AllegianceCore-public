using Allegiance.Core.Model;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.Core.Recording;

/// <summary>SB1 — the few moments known only inside the tick. Called on the simulation thread; must neither allocate nor
/// change anything.</summary>
public interface IBattleObserver
{
    /// <summary>A model entered a sector: created, launched or moved there.</summary>
    void ModelAdded(Sector sector, Sim.Model model);
    /// <summary>A model left a sector, whatever the reason.</summary>
    void ModelRemoved(Sector sector, Sim.Model model);
    /// <summary>A round or missile is about to be resolved against <paramref name="target"/>. If it leaves its sector
    /// before <see cref="ContactOver"/>, this is what it hit.</summary>
    void Contact(object ordnance, object target, Vector3 point, double time);
    void ContactOver();
}
