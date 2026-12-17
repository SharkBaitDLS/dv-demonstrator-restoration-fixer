using System;
using System.Collections.Generic;
using System.Linq;
using DRF.Model;
using DRF.World;
using DV.LocoRestoration;
using DV.ServicePenalty;
using DV.ThingTypes;
using DV.Utils;

namespace DRF.Restore;

// Clears cars out of the career manager's owned vehicles that no longer exist and can't come back.
internal static class OwnedVehicleCleanup
{
    internal static IReadOnlyList<string> Read() => [.. Ghosts().Select(g => g.Entry.ID)];

    internal static RestoreOutcome Apply()
    {
        var outcome = new RestoreOutcome { ByHand = true };

        var ghosts = Ghosts();
        if (ghosts.Count == 0)
        {
            outcome.Note("There were no missing cars to clear from the owned vehicles.");
            return outcome;
        }

        var owned = SingletonBehaviour<OwnedCarsStateController>.Instance;
        foreach (var (entry, stashedAs) in ghosts)
        {
            owned.currentlyDestroyedOwnedCarStates.Remove(entry);
            CarLifecycle.ForgetDeletedUnique(stashedAs);
        }
        owned.UpdateSortedList();

        outcome.Note($"Cleared {ghosts.Count} missing car(s) from the owned vehicles: "
            + $"{string.Join(", ", ghosts.Select(g => g.Entry.ID))}.");
        return outcome;
    }

    // A deleted unique car is listed until the next one spawned of its livery takes its number back, so
    // an entry is only a ghost when that can't happen.
    private static List<(StagedOwnedCarDebt Entry, TrainCarLivery? StashedAs)> Ghosts()
    {
        var ghosts = new List<(StagedOwnedCarDebt, TrainCarLivery?)>();
        if (!WorldState.IsInGame || !AStartGameData.carsAndJobsLoadingFinished) return ghosts;

        var owned = SingletonBehaviour<OwnedCarsStateController>.Instance;
        if (owned == null || owned.currentlyDestroyedOwnedCarStates.Count == 0) return ghosts;

        if (CarLifecycle.DeletedUniques() is not { } stash) return ghosts;

        var present = new HashSet<string>(
            owned.existingOwnedCarStates.Where(e => e.car != null).Select(e => e.car.ID), StringComparer.Ordinal);

        foreach (var entry in owned.currentlyDestroyedOwnedCarStates)
        {
            var livery = stash.TryGetValue(entry.ID, out var stashed) ? stashed : null;
            if (livery != null && !present.Contains(entry.ID) && CanRespawn(livery)) continue;
            ghosts.Add((entry, livery));
        }
        return ghosts;
    }

    private static bool CanRespawn(TrainCarLivery livery)
    {
        var restorations = LocoRestorationController.allLocoRestorationControllers
            .Where(c => c != null && (c.locoLivery == livery || c.secondCarLivery == livery))
            .ToList();
        if (restorations.Any(c => Holds(WorldState.Loco(c), livery) || Holds(WorldState.SecondCar(c), livery)))
            return false;
        if (restorations.Count > 0) return true;

        if (GarageCarSpawner.Spawners.TryGetValue(livery, out var garage) && garage != null)
            return garage.garageCars == null || garage.GetCar(livery) == null;

        var spawner = SingletonBehaviour<CarSpawner>.Instance;
        return spawner.vehiclesWithoutGarage.Contains(livery)
            && !spawner.AllCars.Any(car => Holds(car, livery));
    }

    private static bool Holds(TrainCar? car, TrainCarLivery livery) => car != null && car.carLivery == livery;
}
