namespace RaymarchedPlumeTrails
{
    // The switch in the right-click menu of an engine (added to every engine part by Patches/engine_switch.cfg; needs ModuleManager).
    // Off: the mod does nothing with this engine - no trail, mist, flames, haze or light - and the engine's own smoke is shown again.
    public class ModuleRaymarchedPlumeTrails : PartModule
    {
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Plume Trails")]
        [UI_Toggle(disabledText = "Off", enabledText = "On", affectSymCounterparts = UI_Scene.All)]
        public bool effects = true;

        // off: this engine keeps its Waterfall flame, the smoke stays
        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Real flame")]
        [UI_Toggle(disabledText = "Off", enabledText = "On", affectSymCounterparts = UI_Scene.All)]
        public bool flame = true;
    }
}
