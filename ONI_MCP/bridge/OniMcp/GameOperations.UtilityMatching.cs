using System.Collections.Generic;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static bool MatchingUtilityItem(int cell, BuildingDef def, IList<Tag> selected)
        {
            GameObject item = Grid.Objects[cell, (int)def.TileLayer];
            // Grid can retain a managed wrapper after native destruction. Unity's
            // equality operator checks that lifetime; ?. only checks CLR null.
            if (item == null) return false;
            var building = item.GetComponent<Building>();
            var element = item.GetComponent<PrimaryElement>();
            return building != null && building.Def == def && element != null && selected.Count > 0 &&
                element.Element.tag == selected[0] && item.GetComponent<KAnimGraphTileVisualizer>() != null;
        }
    }
}
