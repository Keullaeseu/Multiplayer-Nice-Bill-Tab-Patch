using HarmonyLib;
using Multiplayer.API;
using Multiplayer.Compat;
using Verse;

namespace MultiplayerNiceBillTabPatch.Source.Mods;

public partial class NiceBillTab
{
    #region Unfinished cancel (vanilla gizmo forced sync)

    // The vanilla UnfinishedThing cancel gizmo (UnfinishedThing.<GetGizmos>b__28_0)
    // is registered by MP, but in practice the cancel stays one-sided: it runs
    // on the clicking side and never takes effect on the other, desyncing on the
    // refund roll inside UnfinishedThing.Destroy. So we take it over with our own
    // command carrying def/recipe/click-position alongside the reference.
    // When the reference resolves the behavior is identical to vanilla; otherwise
    // we re-resolve deterministically (same-cell match) or skip loudly.
    // DIAG logging stays until this proves itself in soak testing.
    // The b__28 debug ID is compiler-generated for this exact vanilla build
    // (1.6.4871); a missing method only logs and leaves vanilla behavior.
    private static void PatchUnfinishedCancelGizmo()
    {
        try
        {
            var original = AccessTools.DeclaredMethod(typeof(UnfinishedThing), "<GetGizmos>b__28_0");
            if (original == null)
            {
                Log.Warning($"{LogPrefix} Unfinished cancel gizmo not found - vanilla cancel left as-is.");
                return;
            }

            MpCompat.harmony.Patch(original,
                new HarmonyMethod(typeof(NiceBillTab), nameof(Prefix_UnfinishedCancelGizmo))
                    { priority = Priority.First });
        }
        catch (Exception exception)
        {
            Log.Warning($"{LogPrefix} Unfinished cancel patch failed: {exception.GetType().Name}");
        }
    }

    private static bool Prefix_UnfinishedCancelGizmo(UnfinishedThing __instance)
    {
        if (!MP.IsInMultiplayer || MP.IsExecutingSyncCommand) return true;
        if (__instance == null || !__instance.Spawned) return true;
        SyncedCancelUnfinished(__instance, __instance.def, __instance.Recipe, __instance.Position);
        return false;
    }

    [MpCompatSyncMethod(SyncContext.MapSelected)]
    private static void SyncedCancelUnfinished(UnfinishedThing target, ThingDef thingDef, RecipeDef recipe,
        IntVec3 clickPosition)
    {
        var resolved = target != null && !target.Destroyed && target.Spawned ? target : null;
        var viaFallback = false;
        if (resolved == null)
        {
            resolved = FindUnfinishedFallback(thingDef, recipe, clickPosition, target);
            viaFallback = resolved != null;
        }

        if (resolved == null)
        {
            Log.Warning(
                $"{LogPrefix} CancelUnfinished SKIPPED: target gone and no fallback match (recipe={recipe?.defName}, pos={clickPosition}).");
            return;
        }

        if (viaFallback)
            Log.Warning(
                $"{LogPrefix} CancelUnfinished FALLBACK: executing on {resolved} (recipe={recipe?.defName}, workLeft={resolved.workLeft}, bill={(resolved.BoundBill != null ? resolved.BoundBill.loadID.ToString() : "none")}) at {resolved.Position} instead of missing target.");
        else
            Log.Message(
                $"{LogPrefix} CancelUnfinished executing on {resolved} (recipe={recipe?.defName}, workLeft={resolved.workLeft}, bill={(resolved.BoundBill != null ? resolved.BoundBill.loadID.ToString() : "none")}) at {resolved.Position}.");
        resolved.Destroy(DestroyMode.Cancel);
    }

    private static UnfinishedThing FindUnfinishedFallback(ThingDef thingDef, RecipeDef recipe,
        IntVec3 clickPosition, UnfinishedThing primary)
    {
        var map = primary != null ? primary.MapHeld : Find.CurrentMap;
        if (map == null || thingDef == null) return null;
        // Same cell only: the clicked item never moves, so anything further away
        // is a different item - destroying it would be worse than skipping loudly.
        foreach (var thing in map.listerThings.ThingsOfDef(thingDef))
        {
            if (thing is not UnfinishedThing unfinished || unfinished.Destroyed || !unfinished.Spawned) continue;
            if (unfinished.Recipe != recipe) continue;
            if (unfinished.Position != clickPosition) continue;
            return unfinished;
        }

        return null;
    }

    #endregion
}