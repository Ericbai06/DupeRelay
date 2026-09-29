namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The answer `FlopStates.FlopForward` gets when it asks whether the fish
    /// it is about to move is on screen.
    /// </summary>
    /// <remarks>
    /// FlopForward is a SIM_33ms update action, so its cadence and its `dt` are
    /// already canonical, and it ends in `smi.transform.SetPosition` -- it moves
    /// the creature through the world. What it guards that write with is not:
    ///
    ///     if (!component.IsVisible()
    ///         || (currentFrame &gt;= def.frameToFlopStart
    ///             &amp;&amp; currentFrame &lt;= def.frameToFlopEnd))
    ///
    /// Both terms are properties of this player rather than of the world.
    /// `IsVisible` returns the flag `KBatchedAnimUpdater.UpdateVisibility` last
    /// wrote, and that sweep takes its rectangle from
    /// `Grid.GetVisibleCellRangeInActiveWorld`, which is
    /// `Camera.main.ViewportToWorldPoint` of the viewport corners -- where this
    /// player is looking and how far they have zoomed out. `currentFrame` is
    /// advanced by `Time.deltaTime`, this process's own frame rate. So two peers
    /// watching the same pond from different places, or one watching it and one
    /// not, move the same Pacu a different distance per canonical tick.
    ///
    /// The canonical answer is "not visible", and it is the only one of the two
    /// that removes both terms at once: the `!IsVisible()` disjunct
    /// short-circuits, so the render-clocked `currentFrame` window is never
    /// consulted and the fish advances once per sim update, always. Answering
    /// "visible" instead would swap a camera dependency for a frame-rate one and
    /// fix nothing.
    ///
    /// It is also the behaviour the colony already has almost everywhere: a
    /// player looks at one part of their base at a time, so nearly every fish in
    /// the world is off screen and already flopping on this branch. What changes
    /// is what a watching player sees -- a fish under the camera now slides
    /// continuously instead of only during frames 23 to 36 of its flop anim.
    /// That is cosmetic, and it is the direction that makes what you look at
    /// stop changing what happens.
    ///
    /// Outside a session the game's own answer is returned untouched.
    /// `KBatchedAnimController.IsVisible` itself is deliberately left alone: it
    /// is what the renderer culls by, and answering it globally would stop the
    /// game drawing anything.
    /// </remarks>
    internal static class CanonicalFlopVisibility
    {
        internal static bool Read(KBatchedAnimController controller)
            => !CanonicalSessionWindow.IsOpen && controller.IsVisible();
    }
}
