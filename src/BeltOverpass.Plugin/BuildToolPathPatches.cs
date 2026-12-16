using HarmonyLib;

namespace BeltOverpass
{
    [HarmonyPatch(typeof(BuildTool_Path), nameof(BuildTool_Path.DeterminePreviews))]
    internal static class DeterminePreviewsPatch
    {
        private static void Postfix(BuildTool_Path __instance)
        {
            OverpassController.AfterDeterminePreviews(__instance);
        }
    }

    [HarmonyPatch(typeof(BuildTool), nameof(BuildTool.UpdateCollidersForCursor))]
    internal static class UpdateCollidersForCursorPatch
    {
        private static void Postfix(BuildTool __instance)
        {
            if (__instance is BuildTool_Path tool)
                OverpassController.AfterNativeColliderActivation(tool);
        }
    }

    [HarmonyPatch(typeof(BuildTool_Path), nameof(BuildTool_Path.CheckBuildConditions))]
    internal static class CheckBuildConditionsPatch
    {
        private static void Postfix(BuildTool_Path __instance, ref bool __result)
        {
            __result = OverpassController.AfterNativeCheck(__instance, __result);
            string status = OverpassController.GetCursorStatus(__instance);
            if (!string.IsNullOrEmpty(status) && __instance.actionBuild?.model != null)
            {
                if (__result)
                    __instance.actionBuild.model.cursorText += "\n<color=#8fe9ff>[Overpass] " + status + "</color>";
                else if (OverpassController.IsSearchActive(__instance))
                    __instance.actionBuild.model.cursorText += "\n<color=#8fe9ff>[Overpass] " + status + "</color>";
            }
        }
    }

    [HarmonyPatch(typeof(BuildTool_Path), nameof(BuildTool_Path.CreatePrebuilds))]
    internal static class CreatePrebuildsPatch
    {
        private static void Postfix(BuildTool_Path __instance)
        {
            OverpassController.PathCommitted(__instance);
        }
    }

    [HarmonyPatch(typeof(BuildTool_Path), nameof(BuildTool_Path._OnClose))]
    internal static class PathClosePatch
    {
        private static void Postfix(BuildTool_Path __instance)
        {
            OverpassController.ToolClosed(__instance);
        }
    }
}
