using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The answer `FallingWater.SpawnLiquidTopDecor` gets when it asks whether
    /// the cell it is about to decorate is on screen.
    /// </summary>
    /// <remarks>
    /// This is the fifth camera read found writing into the simulation, and
    /// unlike the flopping fish it is not a movement -- it is mass.
    /// `SpawnLiquidTopDecor` returns true only when it actually created mist,
    /// and creating mist requires `CameraController.Instance.IsVisiblePos`. Its
    /// caller, `FallingWater.AddParticle`, uses the two returned booleans -- one
    /// for the cell to the left, one to the right -- to choose where the
    /// particle starts:
    ///
    ///     bool flag  = !skip_decor &amp;&amp; SpawnLiquidTopDecor(time, Grid.CellLeft(num), ...);
    ///     bool flag2 = !skip_decor &amp;&amp; SpawnLiquidTopDecor(time, Grid.CellRight(num), ...);
    ///     ... vector3 shifted differently in each of the four cases ...
    ///     int num6 = Grid.PosToCell(vector3);
    ///     physics.Add(new ParticlePhysics(vector3, ...));
    ///
    /// So the camera decides a cell index, and that particle later lands and is
    /// handed to `SimMessages.AddRemoveSubstance` with its mass, temperature and
    /// disease count. Two peers looking at different parts of the same colony
    /// put the same liquid into different cells.
    ///
    /// It is on the critter path as well as the plumbing path. The callers of
    /// `AddParticle` are `CreatureCalorieMonitor.Stomach.PoopInStorage`,
    /// `ElementConverter.ConvertMass`, `EnergyGenerator.Emit`,
    /// `BottleEmptier.Emit`, `Dumpable.Dump`,
    /// `MechanicalSurfboardWorkable.OnWorkTick`, `Exhaust`,
    /// `WorldDamage.DelayedSpawnFX` and `Game.StepTheSim` -- so this boolean
    /// decides the landing cell for a critter's poop and for every
    /// element-converter output, not only for native liquid spawns.
    ///
    /// The canonical answer is "not visible", for the same two reasons as the
    /// flop guard and one more. It is what almost every falling particle in the
    /// colony already gets, since a player looks at one place at a time; it
    /// costs only the mist sprite, which is decoration; and answering "visible"
    /// instead would be actively worse than a desync -- `SpawnMist` allocates an
    /// FX object and files it in `mistAlive`, so a constant true would spawn and
    /// retain mist for every falling liquid in the world at once.
    ///
    /// Scoped to this one call site. `CameraController.IsVisiblePos` has seven
    /// callers in the assembly; the other six are audio and FX culling, where
    /// answering "never visible" would silence the game.
    ///
    /// Outside a session the game's own answer is returned untouched, so single
    /// player keeps its mist and its vanilla particle offsets.
    /// </remarks>
    internal static class CanonicalLiquidDecorVisibility
    {
        internal static bool Read(CameraController controller, Vector3 position)
            => !CanonicalSessionWindow.IsOpen && controller.IsVisiblePos(position);
    }
}
