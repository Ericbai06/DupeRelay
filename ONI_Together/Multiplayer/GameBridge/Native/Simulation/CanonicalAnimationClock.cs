using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Advances world animation time once per canonical sub-step instead of
    /// once per rendered frame, and makes every animated controller read that
    /// one clock.
    /// </summary>
    /// <remarks>
    /// Animation is a simulation input for anything that moves on a path.
    /// TransitionDriver.BeginTransition subscribes to GameHashes.
    /// AnimQueueComplete for every *non-looping* transition; OnAnimComplete
    /// sets isComplete, and UpdateTransition -- which runs from
    /// Navigator.SimEveryTick, on the sim clock -- then writes
    /// transform.SetPosition(targetPos) and calls AdvancePath(). So the flag is
    /// raised on one clock and spent on another.
    ///
    /// It splits critter movement exactly down the middle. In
    /// GameNavGrids.CreateWalkerNavigation -- Hatch, Divergent Beetle,
    /// Divergent Worm -- only the flat (1,0) step is built with
    /// is_looping: true; the (1,1), (2,0), (1,-1), (1,-2) and (1,2) hops, drops
    /// and diagonals are all is_looping: false, and Drecko's floor, wall and
    /// ceiling transitions likewise. A looping step is integrated by
    /// UpdateTransition's own `position.x += dt * speed` and is already
    /// canonical; a non-looping one waits for an animation to finish. A
    /// critter's sideways walk is therefore sim-clocked and its step up is
    /// wall-clocked, which is why the diverging Navigators were critters while
    /// the duplicants -- who mostly walk flat corridors -- agreed.
    ///
    /// Two render-clocked things advance that animation. AnimEventManager.Update
    /// is called from Global.Update and adds Time.deltaTime to every playing
    /// anim's elapsedTime, firing TriggerStop -- and so AnimQueueComplete -- for
    /// whichever reached its last frame. KBatchedAnimController.UpdateAnim,
    /// called from KBatchedAnimUpdater.LateUpdate, adds the same Time.deltaTime
    /// to the controller's own copy of elapsedTime, and pushes that copy into
    /// the event manager whenever the two drift more than 0.01s apart. Which of
    /// the two owns a given creature depends on whether it is on screen, because
    /// UpdateAnim early-returns for an invisible controller.
    ///
    /// The repair keeps one clock and gives it to both. The event manager's
    /// game-anim half advances by <see cref="SimSubStepSeconds"/> once per
    /// canonical sub-step and by nothing at all on a rendered frame, so its
    /// elapsedTime is a pure function of canonical ticks. Every controller that
    /// has an entry there stops keeping its own count and reads that one
    /// instead: <see cref="SlaveToEventManager"/> copies the manager's time in
    /// before UpdateAnim runs and hands it dt = 0, which also makes the push-back
    /// condition false, so nothing writes a rendered frame's time back.
    /// <see cref="SyncBeforeVisibilityChange"/> closes the same hole at the
    /// other end, where SetVisiblity(true) pushes the controller's frozen
    /// off-screen time into the manager and would otherwise rewind the whole
    /// world's animation clock whenever a player scrolled.
    ///
    /// The trade, stated plainly: world animations now run at sim rate rather
    /// than at real time. At normal speed those are the same 60 steps a second;
    /// at 3x, critters animate three times as fast, and while the session holds
    /// for a peer they stop. That is the point -- an animation that gates a
    /// simulation transition has to advance with the simulation -- but it is a
    /// visible change and not only an internal one.
    ///
    /// Presentation is deliberately excluded. Controllers with
    /// VisibilityType.Always are the UI ones -- StartAnimEventSequence passes
    /// exactly that test as the event manager's use_unscaled_time flag, so the
    /// manager's second, unscaled half holds the same set -- and both keep
    /// running on Time.unscaledDeltaTime at the render rate. That is what leaves
    /// the loading screen animating while a joiner loads a world, when no
    /// canonical sub-step is running at all.
    ///
    /// Two residues are known and left. A controller that never registers with
    /// the event manager -- KAnimControllerBase.StartAnimEventSequence skips
    /// layered ones -- has no canonical time to read, so it keeps the game's own
    /// render-clocked advance rather than being frozen. And KBatchedAnimUpdater
    /// still decides *which* controllers it calls UpdateAnim on from the camera;
    /// what this removes is that being looked at changes the answer, not that
    /// the list is built from a camera.
    /// </remarks>
    internal static class CanonicalAnimationClock
    {
        /// <summary>
        /// The same 1/60s quantum StateMachineUpdater builds every sim bucket
        /// group with.
        /// </summary>
        private const float SimSubStepSeconds = 1f / 60f;

        /// <summary>
        /// True only inside <see cref="DriveSubStep"/>.
        /// </summary>
        /// <remarks>
        /// A plain field and not a volatile one: both the canonical sub-step
        /// that sets it and Global.Update, the only other caller of the method
        /// it guards, run on Unity's main thread.
        /// </remarks>
        private static bool _driving;

        /// <summary>
        /// What AnimEventManager.Update's game-anim half advances by.
        /// </summary>
        /// <remarks>
        /// Zero on a rendered frame rather than a refusal of the whole method,
        /// because the same method also serves the UI half and drains the
        /// finished-animation list. The game's own guard does the rest: its
        /// inner Update returns immediately on `dt &lt;= 0f`, so a rendered frame
        /// costs one comparison and touches no game animation.
        /// </remarks>
        internal static float SimulationDeltaTime()
        {
            if (!CanonicalSessionWindow.IsOpen) return Time.deltaTime;
            return _driving ? SimSubStepSeconds : 0f;
        }

        /// <summary>
        /// What the same method's UI half advances by.
        /// </summary>
        /// <remarks>
        /// Real unscaled time on every rendered frame, exactly as before, and
        /// nothing on the canonical pass -- otherwise the UI would take one
        /// extra real frame's worth of animation per sub-step and run at
        /// whatever multiple of real time the sim happened to be at.
        /// </remarks>
        internal static float PresentationDeltaTime()
            => CanonicalSessionWindow.IsOpen && _driving
                ? 0f
                : Time.unscaledDeltaTime;

        /// <summary>
        /// One animation-event pass, on the canonical clock.
        /// </summary>
        internal static void DriveSubStep()
        {
            AnimEventManager events = Singleton<AnimEventManager>.Instance;
            if (events == null) return;
            _driving = true;
            // A finally and not a plain assignment: the pass ends in
            // TriggerStop, which raises AnimQueueComplete into state machines,
            // and a state machine that throws must not leave every later
            // rendered frame advancing world animations by a sub-step.
            try { events.Update(); }
            finally { _driving = false; }
        }

        /// <summary>
        /// Hands one controller the canonical time and stops it counting its
        /// own.
        /// </summary>
        /// <remarks>
        /// Called before the game's UpdateAnim rather than after, so the copy
        /// lands ahead of the two things the original does with it: the
        /// push-back test, which now compares the manager's time with itself
        /// and stays false, and UpdateFrame, which renders it.
        ///
        /// TriggerStop cannot race between the two clocks any more.
        /// AnimEventManager.Update stops an animation as soon as its frame
        /// index reaches numFrames - 1, while UpdateFrame stops it only once
        /// elapsedTime passes the whole duration -- a frame later. Both now read
        /// the same time, so the manager's canonical pass always gets there
        /// first and sets `stopped`, on which UpdateFrame returns immediately.
        /// </remarks>
        internal static void SlaveToEventManager(
            KBatchedAnimController controller,
            ref float dt)
        {
            if (TryPull(controller)) dt = 0f;
        }

        /// <summary>
        /// Keeps a controller coming back on screen from rewinding the world's
        /// animation clock.
        /// </summary>
        /// <remarks>
        /// SetVisiblity(true) ends in UpdateAnimEventSequenceTime(), which
        /// writes the controller's elapsedTime into the event manager. An
        /// off-screen controller is not in the updater's list at all, so that
        /// value is however far it had got when the camera last left it.
        /// Copying the manager's time in first makes that write a no-op instead
        /// of a rewind.
        ///
        /// The push is left in place rather than refused, because
        /// UpdateAnimEventSequenceTime is also how SetPositionPercent drives
        /// every meter in the game to a deliberate position; that is a real
        /// write and must keep working.
        /// </remarks>
        internal static void SyncBeforeVisibilityChange(
            KBatchedAnimController controller,
            bool becomingVisible)
        {
            if (becomingVisible) TryPull(controller);
        }

        /// <summary>
        /// Copies the event manager's time into the controller, or says it
        /// could not.
        /// </summary>
        /// <remarks>
        /// False for a UI controller, which stays on real time; false for one
        /// with no event-manager entry, which has no canonical time to read.
        /// StartAnimEventSequence skips layered controllers, so those keep the
        /// game's own render-clocked advance rather than being frozen by a dt
        /// of zero they could never make up.
        /// </remarks>
        internal static bool TrySynchronizeWorldController(KBatchedAnimController controller) => TryPull(controller);

        private static bool TryPull(KBatchedAnimController controller)
        {
            if (!CanonicalSessionWindow.IsOpen) return false;
            // Unity's equality, which is also what catches a controller whose
            // GameObject has already been destroyed.
            if (controller == null) return false;
            if (controller.visibilityType == KAnimControllerBase.VisibilityType.Always)
                return false;
            AnimEventManager events = controller.aem;
            if (events == null || !controller.eventManagerHandle.IsValid())
                return false;
            controller.SetElapsedTime(
                events.GetElapsedTime(controller.eventManagerHandle));
            return true;
        }
    }
}
