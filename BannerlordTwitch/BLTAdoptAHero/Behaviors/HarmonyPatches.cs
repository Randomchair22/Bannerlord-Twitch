using System;
using System.Collections.Generic;
using System.Reflection;
using Helpers;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using BannerlordTwitch.Util;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.ViewModelCollection.KingdomManagement.Diplomacy;
using TaleWorlds.CampaignSystem.CampaignBehaviors.AiBehaviors;
using TaleWorlds.CampaignSystem.Siege;
using System.Linq;
using TaleWorlds.CampaignSystem.MapEvents;
using System.Runtime.CompilerServices;
using BLTAdoptAHero.Behaviors;

namespace BLTAdoptAHero
{
    public static class AdoptedHeroFlags
    {
        public static bool _allowKingdomMove = false;
        public static bool _allowDiplomacyAction = false;
        public static bool _allowBLTArmyCreation = false;
        public static bool _allowAIjoinBLT = GlobalCommonConfig.Get().AllowAIJoinBLT;
    }

    #region FactionDiscontinuationCampaignBehavior
    [HarmonyPatch(typeof(FactionDiscontinuationCampaignBehavior))]
    internal static class FactionDiscontinuationPatches
    {
        // 1. Define the Delegate for the private method: 
        //    It must include the instance (__instance) as the first parameter.
        private delegate void FinalizeMapEventsDelegate(FactionDiscontinuationCampaignBehavior instance, Clan clan);

        // 2. Static field to hold the callable delegate
        private static FinalizeMapEventsDelegate FinalizeMapEvents;

        // 3. Static Constructor: Runs once to initialize the delegate via Reflection.
        static FactionDiscontinuationPatches()
        {
            Type instanceType = typeof(FactionDiscontinuationCampaignBehavior);
            // Get the private instance method "FinalizeMapEvents"
            MethodInfo methodInfo = instanceType.GetMethod("FinalizeMapEvents", BindingFlags.NonPublic | BindingFlags.Instance);

            if (methodInfo != null)
            {
                // Create the delegate from the MethodInfo
                FinalizeMapEvents = (FinalizeMapEventsDelegate)Delegate.CreateDelegate(
                    typeof(FinalizeMapEventsDelegate),
                    null,
                    methodInfo
                );
            }
            // Optional: If methodInfo is null, FinalizeMapEvents remains null, 
            // which the Prefix should handle.
        }

        [HarmonyPrefix]
        [HarmonyPatch("DiscontinueClan")]
        private static bool Prefix_DiscontinueClan(Clan clan)
        {
            if ((clan?.Leader != null && clan.Leader.IsAdopted()) || clan.Name.ToString().ToLower().Contains("vassal"))
            {
                try
                {
#if DEBUG
                    Log.Trace("[BLT] Prevented DiscontinueClan for adopted leader clan");
#endif
                    return false; // skip original -> clan not destroyed
                }
                catch (Exception ex)
                {
                    Log.Error($"[BLT] Prefix_DiscontinueClan error: {ex}");
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch("CanClanBeDiscontinued")]
        private static bool Prefix_CanClanBeDiscontinued(Clan clan, ref bool __result)
        {
            if ((clan?.Leader != null && clan.Leader.IsAdopted()) || clan.Name.ToString().ToLower().Contains("vassal"))
            {
                try
                {
                    __result = false;
#if DEBUG
                    Log.Trace("[BLT] CanClanBeDiscontinued -> false for adopted leader clan");
#endif
                    return false; // skip original
                }
                catch (Exception ex)
                {
                    Log.Error($"[BLT] Prefix_CanClanBeDiscontinued error: {ex}");
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch("DiscontinueKingdom")]
        private static bool Prefix(Kingdom kingdom, FactionDiscontinuationCampaignBehavior __instance)
        {
            try
            {
                // Safety check: if reflection failed, log and let the original method run
                if (FinalizeMapEvents == null)
                {
                    Log.Error("[BLT] FinalizeMapEvents delegate is null. Running original method.");
                    return true;
                }

                // Re-implement the original method's logic here
                foreach (Clan clan in new List<Clan>(kingdom.Clans))
                {
                    FinalizeMapEvents(__instance, clan);
                    // YOUR CUSTOM LOGIC: Check if the clan leader is adopted
                    if (clan.Leader != null && clan.Leader.IsAdopted())
                    {
                        AdoptedHeroFlags._allowKingdomMove = true;
                        ChangeKingdomAction.ApplyByLeaveKingdom(clan);
                        AdoptedHeroFlags._allowKingdomMove = false;
#if DEBUG
                        Log.Trace("[BLT] DiscontinueKingdom success ");
#endif
                    }
                    else
                    {

                        ChangeKingdomAction.ApplyByLeaveByKingdomDestruction(clan, true);
                    }
                }

                // Re-implement the rest of the original method
                kingdom.RulingClan = null;
                DestroyKingdomAction.Apply(kingdom);

                // CRITICAL: Return false to prevent the original method from running
                return false;
            }
            catch (Exception ex)
            {
                // If anything goes wrong, log the error and run the original method to be safe
                Log.Error($"[BLT] DiscontinueKingdom Prefix error: {ex}");
                return true;
            }
            finally { AdoptedHeroFlags._allowKingdomMove = false; }
        }
    }
    #endregion

    #region KingdomActions
    [HarmonyPatch(typeof(ChangeKingdomAction))]
    internal static class ChangeKingdomActionPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch("ApplyByJoinToKingdom")]
        private static bool Prefix_ApplyByJoinToKingdom(Clan clan, Kingdom newKingdom)
        {
            if (!AdoptedHeroFlags._allowKingdomMove)
            {
                if ((clan?.Leader != null && clan.Leader.IsAdopted()) || clan.Name.ToString().ToLower().Contains("vassal"))
                {
                    try
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"[BLT] Prefix_ApplyByJoinToKingdom(blt)error: {ex}");
                    }
                }
            }
            if (!AdoptedHeroFlags._allowAIjoinBLT)
            {
                if (clan?.Leader != null && !clan.Leader.IsAdopted() && clan.Leader != Hero.MainHero && newKingdom.Leader.IsAdopted() && !clan.Name.ToString().ToLower().Contains("vassal"))
                {
                    try
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"[BLT] Prefix_ApplyByJoinToKingdom(ai)error: {ex}");
                    }
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch("ApplyByJoinToKingdomByDefection")]
        private static bool Prefix_ApplyByJoinToKingdomByDefection(Clan clan, Kingdom newKingdom)
        {
            if (!AdoptedHeroFlags._allowKingdomMove)
            {
                if ((clan?.Leader != null && clan.Leader.IsAdopted()) || clan.Name.ToString().ToLower().Contains("vassal"))
                {
                    try
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"[BLT] Prefix_ApplyByJoinToKingdom(blt)error: {ex}");
                    }
                }
            }
            if (!AdoptedHeroFlags._allowAIjoinBLT)
            {
                if (clan?.Leader != null && !clan.Leader.IsAdopted() && clan.Leader != Hero.MainHero && newKingdom.Leader.IsAdopted() && !clan.Name.ToString().ToLower().Contains("vassal"))
                {
                    try
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"[BLT] Prefix_ApplyByJoinToKingdom(ai)error: {ex}");
                    }
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch("ApplyByLeaveKingdom")]
        private static bool Prefix_ApplyByLeaveKingdom(Clan clan)
        {
            if (!AdoptedHeroFlags._allowKingdomMove)
            {
                if ((clan?.Leader != null && clan.Leader.IsAdopted()) || clan.Name.ToString().ToLower().Contains("vassal"))
                {
                    try
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"[BLT] Prefix_ApplyByLeaveKingdom error: {ex}");
                    }
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch("ApplyByLeaveWithRebellionAgainstKingdom")]
        private static bool Prefix_ApplyByLeaveWithRebellionAgainstKingdom(Clan clan)
        {
            if (!AdoptedHeroFlags._allowKingdomMove)
            {
                if ((clan?.Leader != null && clan.Leader.IsAdopted()) || clan.Name.ToString().ToLower().Contains("vassal"))
                {
                    try
                    {
                        return false;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"[BLT] Prefix_ApplyByLeaveWithRebellionAgainstKingdom error: {ex}");
                    }
                }
            }
            return true;
        }
    }

        #region Eddy (The Angel)

    [HarmonyPatch(typeof(ChangeKingdomAction), "ApplyInternal")]
    public static class KingdomLeaveGuardPatch
    {
        private static bool _resolved;
        private static bool _bltPresent;
        private static FieldInfo? _allowKingdomMove;

        [HarmonyPrefix]
        static bool Prefix(Clan clan, ref ChangeKingdomAction.ChangeKingdomActionDetail detail)
        {
            try
            {
                RedirectLeaderlessKingdomExit(clan, ref detail);

                if (!IsAiEviction(detail)) return true;
                if (clan == null || clan == Clan.PlayerClan) return true;
                if (!IsBltClan(clan)) return true;
                if (ShouldAllow()) return true;

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static void RedirectLeaderlessKingdomExit(
            Clan clan, ref ChangeKingdomAction.ChangeKingdomActionDetail detail)
        {
            if (detail != ChangeKingdomAction.ChangeKingdomActionDetail.LeaveKingdom) return;

            Kingdom? kingdom = clan?.Kingdom;
            if (kingdom == null || kingdom.Leader != null) return;
            if (clan!.Settlements == null || clan.Settlements.Count == 0) return;

            detail = ChangeKingdomAction.ChangeKingdomActionDetail.LeaveByKingdomDestruction;
        }

        private static bool IsAiEviction(ChangeKingdomAction.ChangeKingdomActionDetail detail)
        {
            return detail == ChangeKingdomAction.ChangeKingdomActionDetail.LeaveKingdom
                || detail == ChangeKingdomAction.ChangeKingdomActionDetail.LeaveWithRebellion
                || detail == ChangeKingdomAction.ChangeKingdomActionDetail.LeaveAsMercenary;
        }

        private static bool IsBltClan(Clan clan)
        {
            string leader = clan.Leader?.Name?.ToString() ?? string.Empty;
            if (leader.Contains("[BLT]") || leader.Contains("[DEV]")) return true;

            string name = clan.Name?.ToString() ?? string.Empty;
            return name.IndexOf("vassal", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool ShouldAllow()
        {
            if (!_resolved) Resolve();

            if (!_bltPresent) return true;              // no BLT, nothing to guard
            if (_allowKingdomMove == null) return false; // BLT changed, stay closed
            return (bool)_allowKingdomMove.GetValue(null);
        }

        private static void Resolve()
        {
            _resolved = true;

            Type? flags = AccessTools.TypeByName("BLTAdoptAHero.AdoptedHeroFlags");
            if (flags == null)
            {
                return;
            }

            _bltPresent = true;
            _allowKingdomMove = AccessTools.Field(flags, "_allowKingdomMove");
        }
    }

        #endregion

    #endregion

    #region ClanKingdomDecisions
    // Constructors must finish: skipping one leaves an allocated, incomplete ballot.
    // Reject AI proposals at the queue boundary instead.
    [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.AddDecision), new Type[] { typeof(KingdomDecision), typeof(bool) })]
    internal static class BltKingdomDecisionQueuePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(KingdomDecision kingdomDecision)
        {
            var proposerClan = kingdomDecision.ProposerClan;
            if (proposerClan == null || proposerClan == Hero.MainHero?.Clan)
                return true; // player-proposed: always allowed

            if (kingdomDecision is MakePeaceKingdomDecision peace)
                return AllowPeaceProposal(proposerClan, peace);

            if (!(kingdomDecision is DeclareWarDecision)
                && !(kingdomDecision is ExpelClanFromKingdomDecision))
                return true;

            if (proposerClan.Kingdom?.Leader != null && proposerClan.Kingdom.Leader.IsAdopted())
            {
#if DEBUG
        Log.Trace($"[BLT] Blocked {kingdomDecision.GetType().Name} proposal for BLT kingdom: {proposerClan.Kingdom.Name}");
#endif
                return false;
            }
            return true;
        }

        private static bool AllowPeaceProposal(Clan proposerClan, MakePeaceKingdomDecision peace)
        {
            Kingdom ownKingdom = proposerClan.Kingdom;
            IFaction other = peace.FactionToMakePeaceWith; // verify name in dnSpy

            bool ownIsBlt = BLTDiplomacyPatches.IsBltControlled(ownKingdom);
            bool otherIsBlt = BLTDiplomacyPatches.IsBltControlled(other);

            if (!ownIsBlt && !otherIsBlt) return true; // nothing BLT-ruled involved

            // AI kingdom wants peace with a BLT-ruled kingdom: convert to a BLT proposal
            if (!ownIsBlt && ownKingdom != null && other is Kingdom bltKingdom)
                BLTDiplomacyBehavior.Current?.HandleAIPeaceAttempt(ownKingdom, bltKingdom);

#if DEBUG
    Log.Trace($"[BLT] Blocked AI peace proposal: {ownKingdom?.Name} -> {other?.Name}");
#endif
            return false;
        }
    }

        //        // Block KingdomPolicyDecision for BLT kingdoms (optional - you might want to keep this)
        //        [HarmonyPatch(typeof(KingdomPolicyDecision), MethodType.Constructor, new Type[] { typeof(Clan), typeof(PolicyObject), typeof(bool) })]
        //        internal static class KingdomPolicyDecisionConstructorPatch
        //        {
        //            [HarmonyPrefix]
        //            private static bool Prefix(Clan proposerClan)
        //            {
        //                if (proposerClan?.Kingdom?.Leader != null && proposerClan.Kingdom.Leader.IsAdopted())
        //                {
        //#if DEBUG
        //                Log.Trace($"[BLT] Blocked KingdomPolicyDecision for BLT kingdom: {proposerClan.Kingdom.Name}");
        //#endif
        //                    return false; // Block decision creation
        //                }
        //                return true;
        //            }
        //        }

    //        // Block SettlementClaimantDecision for BLT kingdoms (fief distribution)
    //        [HarmonyPatch(typeof(SettlementClaimantDecision), MethodType.Constructor, new Type[] { typeof(Clan), typeof(Settlement) })]
    //        internal static class SettlementClaimantDecisionConstructorPatch
    //        {
    //            [HarmonyPrefix]
    //            private static bool Prefix(Clan proposerClan)
    //            {
    //                if (proposerClan?.Kingdom?.Leader != null && proposerClan.Kingdom.Leader.IsAdopted())
    //                {
    //#if DEBUG
    //                Log.Trace($"[BLT] Blocked SettlementClaimantDecision for BLT kingdom: {proposerClan.Kingdom.Name}");
    //#endif
    //                    return false; // Block decision creation
    //                }
    //                return true;
    //            }
    //        }

    //        // Block AnnexationDecision for BLT kingdoms
    //        [HarmonyPatch(typeof(KingdomDecision), "DetermineChooser")]
    //        internal static class DetermineChooserPatch
    //        {
    //            [HarmonyPrefix]
    //            private static bool Prefix(KingdomDecision __instance, ref Clan __result)
    //            {
    //                if (__instance?.Kingdom?.Leader != null && __instance.Kingdom.Leader.IsAdopted())
    //                {
    //                    // For BLT kingdoms, always return null to prevent AI from choosing
    //                    __result = null;
    //#if DEBUG
    //                Log.Trace($"[BLT] Blocked DetermineChooser for BLT kingdom: {__instance.Kingdom.Name}");
    //#endif
    //                    return false;
    //                }
    //                return true;
    //            }
    //        }
    //    }
#endregion

    #region DiplomacyProposalPatches

    //    // Additional safety - block at the proposal level
    //    [HarmonyPatch(typeof(KingdomDiplomacyVM))]
    //    internal static class KingdomDiplomacyVMPatches
    //    {
    //        // This blocks the UI from even showing diplomacy options for BLT kingdoms
    //        [HarmonyPatch("CanProposeAction")]
    //        [HarmonyPrefix]
    //        private static bool Prefix_CanProposeAction(ref bool __result, Kingdom ____playerKingdom)
    //        {
    //            if (____playerKingdom?.Leader != null && ____playerKingdom.Leader.IsAdopted())
    //            {
    //                __result = false;
    // #if DEBUG
    //            Log.Trace($"[BLT] Blocked CanProposeAction in KingdomDiplomacyVM for BLT kingdom");
    //#endif
    //                return false;
    //            }
    //            return true;
    //        }
    //    }

    #endregion

    #region KingdomDecisionProposalBehaviorPatches

    // Block the behavior that creates kingdom decisions
    [HarmonyPatch(typeof(KingdomDecisionProposalBehavior))]
        internal static class KingdomDecisionProposalBehaviorPatches
        {
            [HarmonyPrefix]
            [HarmonyPatch("ConsiderWar")]
            private static bool Prefix_ConsiderWar(Clan clan)
            {
                if (clan?.Kingdom?.Leader != null && clan.Kingdom.Leader.IsAdopted())
                {
#if DEBUG
                    Log.Trace($"[BLT] Blocked ConsiderWar for BLT kingdom: {clan.Kingdom.Name}");
#endif
                    return false;
                }
                return true;
            }
        }
    #endregion

    #region ClanPatches
    [HarmonyPatch(typeof(Clan))]
    internal static class ClanPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch("UpdateBannerColorsAccordingToKingdom")]
        private static bool Prefix_UpdateBannerColorsAccordingToKingdom(Clan __instance)
        {
            if (__instance?.Leader != null && __instance.Leader.IsAdopted())
            {
                try
                {
#if DEBUG
            Log.Trace("[BLT] Blocked UpdateBannerColorsAccordingToKingdom for adopted clan");
#endif
                    return false;
                }
                catch (Exception ex)
                {
                    Log.Error($"[BLT] Prefix_UpdateBannerColorsAccordingToKingdom error: {ex}");
                }
            }
            return true;
        }
    }
    [HarmonyPatch(typeof(DefaultMarriageModel), nameof(DefaultMarriageModel.GetClanAfterMarriage))]
    internal class BLTAfterMarriage
    {
        static void Postfix(DefaultMarriageModel __instance, ref Clan __result, Hero firstHero, Hero secondHero)
        {
            if (firstHero.Clan?.Leader == firstHero || secondHero.Clan?.Leader == secondHero)
                return;

            if (firstHero.IsAdopted() == true || secondHero.IsAdopted() == true)
                return;

            if (firstHero.Clan?.Leader.IsAdopted() == false && secondHero.Clan?.Leader.IsAdopted() == false)
                return;

            if (firstHero.Clan?.Leader.IsAdopted() == true && secondHero.Clan?.Leader.IsAdopted() == true)
                return;

            if (firstHero.Clan.Leader.IsAdopted())
            {
                __result = firstHero.Clan;
            }
            else { __result = secondHero.Clan; }
#if DEBUG
            Log.Trace($"[BLT] Changed marriage clan for {firstHero.FirstName}/{secondHero.FirstName} to {__result.Name}");
#endif
        }
    }
    [HarmonyPatch(typeof(KillCharacterAction), nameof(KillCharacterAction.ApplyInLabor))]
    internal class BLTNoPregnancyDeath_Action
    {
        static bool Prefix(Hero lostMother, bool showNotification)
        {
            if (lostMother.IsAdopted())
            {
#if DEBUG
                Log.Trace($"[BLT] Prevented childbirth death for {lostMother?.Name}");
#endif
                return false;
            }
        return true;
        }

    }

    [HarmonyPatch(typeof(DefaultMarriageModel), nameof(DefaultMarriageModel.IsSuitableForMarriage))]
    internal class BLTMarriageBlock
    {
        static void Postfix(ref bool __result, Hero maidenOrSuitor)
        {
            if (maidenOrSuitor == null) return;
            if (maidenOrSuitor.IsAdopted())
            {
                __result = false;
#if DEBUG
                Log.Trace($"[BLT] Overwrote marriage for adopted hero");
#endif
                return;
            }

            var heirs = Campaign.Current.GetCampaignBehavior<BLTHeirBehavior>()?._heirs;
            if (heirs != null && heirs.Contains(maidenOrSuitor))
            {
#if DEBUG
                Log.Trace($"[BLT] Overwrote marriage for heir");
#endif
                __result = false;
            }
        }
    }

    #endregion

    #region DEATH

    [HarmonyPatch(typeof(KillCharacterAction), "ApplyInternal")]
    internal class BLTNoDeathAllowed
    {
        static bool Prefix(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail actionDetail, bool showNotification, bool isForced = false)
        {           
            if (isForced) return true;
            if (!victim.IsAdopted()) return true;
            if (killer == Hero.MainHero && actionDetail == KillCharacterAction.KillCharacterActionDetail.Executed) return true;
            var config = GlobalCommonConfig.Get();
            if (!config.AllowDeath) return false;
            if (victim.Age > config.MinimumAge) return true;

            return false;
        }
    }


    #endregion

    #region TownFoodStocks

    [HarmonyPatch(typeof(DefaultSettlementFoodModel), "FoodStocksUpperLimit", MethodType.Getter)]
        internal static class FoodStocksUpperLimitUncap
        {
            [HarmonyPrefix]
            public static bool FoodStocksUpperLimitPrefix(ref int __result)
            {
                __result = BLTAdoptAHeroModule.CommonConfig.UncapFoodStocks ? 10000 : 300;
                return false; // Skip original method
            }
        }

        [HarmonyPatch(typeof(Village), "GetHearthLevel")]
        public class HearthExpansionPatch
        {
            [HarmonyPrefix]
            public static bool GetHearthLevelPrefix(Village __instance, ref int __result)
            {
                if (__instance.Hearth >= BLTAdoptAHeroModule.CommonConfig.HearthPerVillageTier)
                {
                    __result = (int)(__instance.Hearth / BLTAdoptAHeroModule.CommonConfig.HearthPerVillageTier);
                }
                else
                {
                    __result = 0;
                }

                // Return false to prevent the original method from running
                return false;
            }
        }
    #endregion

    #region DiplomacyPatches

    [HarmonyPatch]
    public class BLTDiplomacyPatches
    {
        // ── helpers ──────────────────────────────────────────────────────────────

        /// <summary>The player's own faction: their independent clan, or a kingdom they rule.</summary>
        internal static bool IsPlayerSide(IFaction f)
        {
            var pc = Clan.PlayerClan;
            if (f == null || pc == null) return false;
            if (f == pc) return true;
            return f is Kingdom k && k.Leader == Hero.MainHero;
        }

        /// <summary>
        /// True when the faction's own ruler is an adopted hero, so its diplomacy is
        /// driven by viewer commands. A BLT vassal inside an AI-ruled kingdom does NOT
        /// make that kingdom BLT-controlled, and the player's own faction never is.
        /// </summary>
        internal static bool IsBltControlled(IFaction f)
        {
            if (f == null || IsPlayerSide(f)) return false;
            return f.Leader != null && f.Leader.IsAdopted();
        }

        private static void NotifyLeader(IFaction f, string message)
        {
            string name = f.Leader.FirstName.ToString()
                .Replace(BLTAdoptAHeroModule.Tag, "")
                .Replace(BLTAdoptAHeroModule.DevTag, "")
                .Trim();
            Log.LogFeedResponse($"@{name} {message}");
        }

        // ── main patch ───────────────────────────────────────────────────────────

        [HarmonyPrefix]
        [HarmonyPatch(typeof(MakePeaceAction), "ApplyInternal")]
        public static bool Prefix_MakePeaceAction_Apply(
            IFaction faction1,
            IFaction faction2,
            int dailyTributeFrom1To2,
            MakePeaceAction.MakePeaceDetail detail = MakePeaceAction.MakePeaceDetail.Default)
        {
            // Peace that BLT itself sanctioned
            if (AdoptedHeroFlags._allowDiplomacyAction)
                return true;

            bool f1IsBLT = IsBltControlled(faction1);
            bool f2IsBLT = IsBltControlled(faction2);

            // No BLT-ruled side: player vs AI, AI vs AI, AI kingdoms with BLT vassals...
            if (!f1IsBLT && !f2IsBLT)
                return true;

            if (BLTTreatyManager.Current == null)
                return true;

            bool playerInvolved = IsPlayerSide(faction1) || IsPlayerSide(faction2);

            // ── Case 1: minimum war duration not yet met ─────────────────────────
            var k1 = faction1 as Kingdom;
            var k2 = faction2 as Kingdom;

            if (k1 != null && k2 != null &&
                !BLTTreatyManager.Current.CanMakePeace(k1, k2, out string reason))
            {
#if DEBUG
        Log.Trace($"[BLT-Harmony] Blocked peace (min duration): {faction1.Name} <-> {faction2.Name} – {reason}");
#endif
                if (f1IsBLT) NotifyLeader(faction1, $"Peace with {faction2.Name} rejected – {reason}");
                if (f2IsBLT) NotifyLeader(faction2, $"Peace with {faction1.Name} rejected – {reason}");

                Log.ShowInformation($"Peace rejected – {reason}",
                    faction1.Leader?.CharacterObject ?? faction2.Leader?.CharacterObject);

                return false;
            }

            // ── Case 2: exactly one BLT side ─────────────────────────────────────
            if (f1IsBLT != f2IsBLT)
            {
                if (playerInvolved)
                    return true; // player <-> BLT peace goes through

                IFaction aiFaction = f1IsBLT ? faction2 : faction1;
                IFaction bltFaction = f1IsBLT ? faction1 : faction2;
#if DEBUG
        Log.Trace($"[BLT-Harmony] Blocked AI->BLT peace: {aiFaction.Name} -> {bltFaction.Name}. Creating proposal.");
#endif
                if (aiFaction is Kingdom aiKingdom && bltFaction is Kingdom bltKingdom)
                    BLTDiplomacyBehavior.Current?.HandleAIPeaceAttempt(aiKingdom, bltKingdom);

                return false;
            }

            // ── Case 3: both BLT-ruled, unsanctioned ─────────────────────────────
#if DEBUG
    Log.Trace($"[BLT-Harmony] Blocked unsanctioned BLT-BLT peace: {faction1.Name} <-> {faction2.Name}");
#endif
            return false;
        }
    }

    #endregion

    #region ArmyDispersionAndCohesionPatches

    [HarmonyPatch(typeof(Army), "CheckArmyDispersion")]
    internal static class BLT_ArmyDispersionPatch
    {
        private static readonly Dictionary<Army, CampaignTime> ArmyCreationTimes = new();

        static bool Prefix(Army __instance)
        {
            try
            {
                if (__instance?.LeaderParty?.LeaderHero == null)
                    return true;

                // Mercenary armies: MercenaryArmyPatches owns those — skip here
                // (MercenaryArmyPatches.Prefix_CheckArmyDispersion already blocks them)
                //if (MercenaryArmyPatches.IsMercenaryArmy(__instance))
                //    return true;

                if (__instance.LeaderParty == MobileParty.MainParty)
                    return true;

                // Only process armies led by adopted heroes
                if (!__instance.LeaderParty.LeaderHero.IsAdopted())
                    return true;

                // Quick cleanup of stale tracking entry
                if (__instance.LeaderParty?.Army != __instance)
                {
                    ArmyCreationTimes.Remove(__instance);
                    return true;
                }

                // Track creation time
                if (!ArmyCreationTimes.ContainsKey(__instance))
                    ArmyCreationTimes[__instance] = CampaignTime.Now;

                float daysAlive =
                    (float)(CampaignTime.Now.ToDays - ArmyCreationTimes[__instance].ToDays);

                // If no active wars with real factions, allow normal disbanding
                var kingdom = __instance.LeaderParty.MapFaction as Kingdom;
                if (kingdom == null
                    || !FactionManager.GetEnemyFactions(kingdom).Any(f =>
                        f.IsKingdomFaction || (f.IsClan && f.Fiefs.Any())))
                {
                    ArmyCreationTimes.Remove(__instance);
                    return true;
                }

                // Still within minimum lifetime — block dispersion
                if (daysAlive < BLTAdoptAHeroModule.CommonConfig.BLTArmyMinLifetimeDays)
                {
#if DEBUG
                Log.Trace($"[BLT] Blocked dispersion (age {daysAlive:F1}d) for {__instance.LeaderParty.LeaderHero.Name}'s army");
#endif
                    return false;
                }

                // Beyond minimum lifetime but LockBLTArmyCohesion enabled:
                // block dispersion that would have been caused by cohesion only
                // (peace/no-war path already returned above; this blocks the
                //  CohesionDepleted path while leaving LeaderDead etc. through)
                if (BLTAdoptAHeroModule.CommonConfig.LockBLTArmyCohesion
                    && __instance.Cohesion >= 100f)
                {
                    return false; // cohesion can't actually be the problem; skip
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"[BLT] BLT_ArmyDispersionPatch error: {ex}");
                return true;
            }
        }
    }

    /// <summary>
    /// Clamps cohesion to 100 for player BLT armies when LockPlayerArmyCohesion is on.
    /// Mercenary army cohesion is handled separately in MercenaryArmyPatches.
    /// </summary>
    //[HarmonyPatch(typeof(Army), nameof(Army.Cohesion), MethodType.Setter)]
    //internal static class BLT_ArmyCohesionSetterPatch
    //{
    //    static void Postfix(Army __instance)
    //    {
    //        try
    //        {
    //            // Mercenary armies handled in MercenaryArmyPatches — skip
    //            //if (MercenaryArmyPatches.IsMercenaryArmy(__instance)) return;
    //            if (__instance.LeaderParty == MobileParty.MainParty) return;
    //
    //            if (!BLTAdoptAHeroModule.CommonConfig.LockPlayerArmyCohesion) return;
    //
    //            if (__instance.LeaderParty?.LeaderHero?.IsAdopted() == true
    //                && __instance.Cohesion < 100f)
    //            {
    //                __instance.Cohesion = 100f;
    //            }
    //        }
    //        catch (Exception ex)
    //        {
    //            Log.Error($"[BLT] BLT_ArmyCohesionSetterPatch error: {ex}");
    //        }
    //    }
    //}
    #endregion

    #region MilitiaSallyOut
    [HarmonyPatch(typeof(Town), "GetDefenderParties")]
    class Town_GetDefenderParties_Patch
    {
        static bool Prefix(Town __instance, MapEvent.BattleTypes battleType, ref IEnumerable<PartyBase> __result)
        {
            // This replacement reads SiegeEvent.BesiegerCamp.MapFaction, which is only populated
            // while a siege is actually standing. Between assault waves - the settlement is asked
            // for its defenders again while the siege is being rebuilt - those can be null, and
            // the original method copes with that perfectly well. So only take over when the data
            // this patch needs is present, and otherwise let the game's own method run.
            if (__instance?.Settlement?.SiegeEvent?.BesiegerCamp?.LeaderParty?.MapFaction == null)
            {
                return true;
            }

            __result = GetDefenderPartiesWithMilitia(__instance, battleType);
            return false; // Skip original method
        }

        static IEnumerable<PartyBase> GetDefenderPartiesWithMilitia(Town town, MapEvent.BattleTypes battleType)
        {
            if (town?.Settlement == null) yield break;

            yield return town.Settlement.Party;

            // Checked again here, and not only in the Prefix. This is an iterator method: the body
            // does not run when the Prefix builds it, but later, while the caller walks the
            // sequence - by which point the siege may no longer be the one we validated. That
            // deferral is also why a throw from here surfaces in the caller's stack with no BLT
            // frame in sight.
            var besiegerFaction = town.Settlement.SiegeEvent?.BesiegerCamp?.LeaderParty?.MapFaction;
            if (besiegerFaction == null) yield break;

            foreach (MobileParty mobileParty in town.Settlement.Parties)
            {
                if (mobileParty?.MapFaction == null) continue;

                if (mobileParty.MapFaction.IsAtWarWith(besiegerFaction)
                    && mobileParty.IsActive
                    && !mobileParty.IsVillager
                    && !mobileParty.IsCaravan
                    && (!mobileParty.IsMilitia || !town.InRebelliousState)) // FIXED: Militia now included in SallyOut
                {
                    yield return mobileParty.Party;
                }
            }
        }
    }
    #endregion


    #region BlockArmies
    [HarmonyPatch(typeof(Kingdom), "CreateArmy")]
    internal static class BLT_BlockAIArmyCreation
    {
        [HarmonyPrefix]
        private static bool Prefix(Kingdom __instance, Hero armyLeader)
        {
            try
            {
                // Always allow the player
                if (armyLeader == Hero.MainHero)
                    return true;

                var pb = PartyOrderBehavior.Current;

                if (armyLeader?.IsAdopted() == true)
                {
                    // Block all BLT army creation unless a BLT command explicitly allowed it
                    if (!AdoptedHeroFlags._allowBLTArmyCreation)
                    {
#if DEBUG
                    Log.Trace($"[BLT] Blocked unsanctioned BLT army creation by {armyLeader?.Name} in {__instance?.Name}");
#endif
                        return false;
                    }
                    // Sanctioned creation: still respect the per-kingdom block flag
                    return pb == null || !pb.IsBLTArmiesBlocked(__instance);
                }

                // AI hero
                if (pb == null) return true;
                return !pb.IsAIArmiesBlocked(__instance);
            }
            catch (Exception ex)
            {
                Log.Error($"[BLT] BLT_BlockAIArmyCreation Prefix error: {ex}");
                return true; // fail-safe
            }
        }
    }
    #endregion

    #region ClanArmyPatches

    [HarmonyPatch(typeof(Army), "FindBestInitialGatheringSettlement")]
    internal static class BLT_ClanArmyFindGatheringPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Army __instance, Settlement initialHostileTargetSettlement, ref Settlement __result)
        {
            if (__instance.Kingdom != null) return true;
            __result = BLTClanArmyBehavior.FindClanGatherSettlement(__instance) ?? initialHostileTargetSettlement;
            return false;
        }
    }

    #endregion

    #region ClanSiegePatches

    [HarmonyPatch(typeof(AiPartyThinkBehavior), "PartyHourlyAiTick")]
    internal static class BLT_PartyHourlyAiTickPatch
    {
        [HarmonyPrefix]
        static bool Prefix(MobileParty mobileParty)
        {
            try
            {
                // If this party has an active siege order, skip the vanilla AI tick entirely
                // — our PartyOrderBehavior.OnHourlyTickParty handles it instead
                var order = PartyOrderBehavior.Current?.GetActiveOrder(mobileParty.StringId);
                if (order?.Type != PartyOrderType.Siege) return true;
                if (mobileParty.MapFaction.IsKingdomFaction) return true;
                if (mobileParty.MapFaction == Clan.PlayerClan.MapFaction) return true;

                //Log.Trace("AiPartyTick");
                return false; // Skip vanilla tick — prevent Hold/disband interference
            }
            catch (Exception ex)
            {
                Log.Error($"[BLT] BLT_PartyHourlyAiTickPatch error: {ex}");
                return true;
            }
        }
    }

    #endregion

    #region Eddy

        #region Broken Governer Patches

    [HarmonyPatch(typeof(GovernorCampaignBehavior), "DailyTickSettlement")]
    public static class GovernorDailyTickSettlementPatch
    {
        [HarmonyFinalizer]
        static Exception? Finalizer(Exception? __exception, Settlement settlement)
        {
            if (__exception is NullReferenceException)
            {
                return null;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(BuildingsCampaignBehavior), "DailyTickSettlement")]
    public static class BuildingsDailyTickSettlementPatch
    {
        [HarmonyFinalizer]
        static Exception? Finalizer(Exception? __exception, Settlement settlement)
        {
            if (__exception is NullReferenceException)
            {
                return null;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(SettlementClaimantCampaignBehavior), "DailyTickSettlement")]
    public static class SettlementClaimantDailyTickSettlementPatch
    {
        [HarmonyFinalizer]
        static Exception? Finalizer(Exception? __exception, Settlement settlement)
        {
            if (__exception is NullReferenceException)
            {
                return null;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GovernorCampaignBehavior), "DailyTickSettlement")]
    public static class GovernorRepairPatch
    {
        [HarmonyPrefix]
        static void Prefix(Settlement settlement)
        {
            try
            {
                Town town = settlement?.Town;
                Hero governor = town?.Governor;
                if (governor == null) return;

                if (governor.Clan == null)
                {
                    ChangeGovernorAction.RemoveGovernorOfIfExists(town);
                }
            }
            catch (Exception ex) { }
        }
    }

    #endregion

        #region NullSettlement Patch

    [HarmonyPatch]
    public static class NullSettlementAiActionPatch
    {
        // Every SetPartyAiAction entry point whose Settlement argument reaches the
        // TargetSettlement.Party dereference in RecalculateShortTermBehavior.
        private static readonly string[] Actions =
        {
            "GetActionForDefendingSettlement",
            "GetActionForRaidingSettlement",
            "GetActionForBesiegingSettlement",
            "GetActionForVisitingSettlement",
            "GetActionForPatrollingAroundSettlement",
        };

        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in Actions)
            {
                MethodInfo? m = AccessTools.Method(typeof(SetPartyAiAction), name);
                if (m != null) yield return m;
            }
        }

        [HarmonyPrefix]
        static bool Prefix(MobileParty owner, Settlement settlement, MethodBase __originalMethod)
        {
            if (settlement != null) return true;

            string where = __originalMethod?.Name ?? "unknown";
            return false;
        }
    }

    #endregion

        #region Child Equipment on Birth Patch

    // The original patch requires the NavalDLC, so I'll have to convert this one to use
    // equipmentflags instead of templates, as those are a NavalDLC specific feature.

        #endregion

        #region Raiding Null Patch

    [HarmonyPatch(typeof(SetPartyAiAction), nameof(SetPartyAiAction.GetActionForRaidingSettlement),
        new[]
        {
            typeof(MobileParty), typeof(Settlement)
        })]
    public static class RaidNullSettlementPatch
    {
        [HarmonyPrefix]
        static bool Prefix(MobileParty owner, Settlement settlement)
        {
            if (settlement != null) return true;

            return false; // skip the action; the party keeps its current behaviour
        }
    }

        #endregion

    // Marks a [HarmonyPatch] class whose target lives in ANOTHER mod's assembly
    // rather than in stock TaleWorlds code. Those assemblies are not guaranteed
    // to be loaded yet at OnSubModuleLoad (load order decides), so AccessTools
    // would just fail to resolve the type. SubModule holds these back to
    // OnBeforeInitialModuleScreenSetAsRoot, by which point every module's
    // assembly is in the AppDomain.
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class PatchAfterModulesLoadedAttribute : Attribute { }

    #endregion
}
