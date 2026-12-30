using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Other mods that draw the same thing we do: we only look (is it loaded) and tell the player. The exception is what would be drawn twice (OtherMods).
    public static class ModCompat
    {
        private static bool avLogged;

        // Avalanche Plumes: Waterfall flames plus SmokeScreen particle smoke (effects such as "SolidSmoke"). The smoke of those effects is hidden while our trail is on
        // (Hide the engines' own particle smoke), the flames stay, and a motor with a SolidSmoke effect counts as a solid one for the trail.
        public static void NoteAvalanche()
        {
            if (avLogged) return;
            avLogged = true;
            Debug.Log("[PlumeTrails] Avalanche Plumes effects found: motors with a SolidSmoke effect leave the solid-motor trail; their particle smoke is hidden while the trail is on, the Waterfall flames stay");
        }
    }
}
