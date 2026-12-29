using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Other mods that draw the same thing we do. We only LOOK (is it loaded) and tell the player; we never touch another mod's code, settings
    // or save data - each of them has its own switches, and the player decides.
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

        // Firefly draws the glow round the hull at a reentry: ReentryPlasma then adds the wake alone
        private static int firefly = -1;
        public static bool FireflyPresent
        {
            get
            {
                if (firefly < 0)
                {
                    firefly = 0;
                    foreach (AssemblyLoader.LoadedAssembly la in AssemblyLoader.loadedAssemblies) if (la != null && la.name == "Firefly") { firefly = 1; break; }
                }
                return firefly == 1;
            }
        }
    }
}
