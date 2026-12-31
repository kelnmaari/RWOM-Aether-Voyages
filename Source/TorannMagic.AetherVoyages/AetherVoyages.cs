using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.AetherFlow;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherVoyages
{
    public class Building_FieldManaBeacon : Building
    {
        private const float Radius = 6.5f;
        private const int PulseTicks = 500;
        private const int PulsesPerTier = 4;
        public const int MaxHarvestTier = 4;

        private bool harvestActive;
        private int harvestCharge;
        private int harvestSubTicks;

        public bool HarvestActive => harvestActive;
        public int HarvestCharge => harvestCharge;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref harvestActive, "harvestActive", false);
            Scribe_Values.Look(ref harvestCharge, "harvestCharge", 0);
            Scribe_Values.Look(ref harvestSubTicks, "harvestSubTicks", 0);
        }

        public static float GetSurgeRisk(int nextTier) => nextTier switch
        {
            3 => 0.18f,
            4 => 0.32f,
            _ => 0f
        };

        public void SetHarvestActive(bool active)
        {
            harvestActive = active;
            if (!active) harvestSubTicks = 0;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            if ((Find.TickManager.TicksGame + thingIDNumber) % PulseTicks != 0) return;

            var solver = MapComponent_AetherFlow.For(Map)?.Solver;
            if (solver == null) return;

            int r = Mathf.CeilToInt(Radius);
            float rSq = Radius * Radius;
            for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            {
                if (dx * dx + dz * dz > rSq) continue;
                IntVec3 c = new IntVec3(Position.x + dx, 0, Position.z + dz);
                if (!c.InBounds(Map) || !solver.InBounds(c.x, c.z)) continue;
                int idx = solver.CellToIndex(c.x, c.z);
                float d = solver.SampleIndex(idx).Density;
                if (d < 0.80f) solver.AddDensityImmediate(idx, Mathf.Min(0.05f, 0.90f - d));
                solver.ConsumeImpurityImmediate(idx, TMAetherImpurityRegistry.SlotWildSurge, 0.025f);
            }

            if (harvestActive && harvestCharge < MaxHarvestTier)
            {
                harvestSubTicks++;
                if (harvestSubTicks >= PulsesPerTier)
                {
                    harvestSubTicks = 0;
                    AdvanceHarvestTier(solver);
                }
            }
        }

        public bool AdvanceHarvestTier(ViscousAetherSolver solver = null, float? forcedRoll = null)
        {
            if (harvestCharge >= MaxHarvestTier) return false;
            int nextTier = harvestCharge + 1;
            float risk = GetSurgeRisk(nextTier);
            float roll = forcedRoll ?? Rand.Value;
            if (risk > 0f && roll < risk)
            {
                harvestCharge = 0;
                harvestSubTicks = 0;
                harvestActive = false;
                if (solver != null && Map != null)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        IntVec3 c = new IntVec3(Position.x + dx, 0, Position.z + dz);
                        if (!c.InBounds(Map) || !solver.InBounds(c.x, c.z)) continue;
                        int idx = solver.CellToIndex(c.x, c.z);
                        solver.AddImpurityImmediate(idx, TMAetherImpurityRegistry.SlotWildSurge, 0.35f);
                    }
                }
                if (Spawned)
                    Messages.Message("TM_AV_HarvestSurge".Translate(), this, MessageTypeDefOf.NegativeEvent, false);
                return false;
            }
            harvestCharge = nextTier;
            if (Spawned)
                Messages.Message("TM_AV_HarvestTierUp".Translate(harvestCharge, MaxHarvestTier), this, MessageTypeDefOf.PositiveEvent, false);
            return true;
        }

        public int ClaimHarvest()
        {
            if (!Spawned || Map == null || harvestCharge <= 0) return 0;
            int tier = harvestCharge;
            harvestCharge = 0;
            harvestSubTicks = 0;
            harvestActive = false;

            IntVec3 dropCell = InteractionCell.InBounds(Map) ? InteractionCell : Position;
            TryDrop("TM_ManaCrystal_Pure", dropCell, tier >= 3 ? 2 : 1);
            if (tier >= 2)
                TryDrop("TM_AT_Canister_Pure", dropCell, 1); // Trade synergy
            if (tier >= 3)
                TryDrop("TM_AE_QuicksilverDew", dropCell, 1); // Ecology synergy
            if (tier >= 4)
            {
                if (!TryDrop("TM_AR_SealedRelic", dropCell, 1) // Relics synergy
                    && !TryDrop("TM_MM_UnknownAspect", dropCell, 1)) // Metamagic synergy
                {
                    TryDrop("TM_ManaCrystal_Anima", dropCell, 2);
                }
            }

            Messages.Message("TM_AV_HarvestClaimed".Translate(tier), this, MessageTypeDefOf.PositiveEvent, false);
            return tier;
        }

        private bool TryDrop(string defName, IntVec3 cell, int count)
        {
            ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (d == null) return false;
            Thing t = ThingMaker.MakeThing(d);
            t.stackCount = Math.Min(count, Math.Max(1, d.stackLimit));
            GenPlace.TryPlaceThing(t, cell, Map, ThingPlaceMode.Near);
            return true;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos()) yield return g;
            yield return new Command_Toggle
            {
                defaultLabel = "TM_AV_HarvestToggleLabel".Translate(),
                defaultDesc = "TM_AV_HarvestToggleDesc".Translate(),
                icon = TexCommand.DesirePower,
                isActive = () => harvestActive,
                toggleAction = () => SetHarvestActive(!harvestActive)
            };
            if (harvestCharge > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "TM_AV_HarvestClaimLabel".Translate(harvestCharge),
                    defaultDesc = "TM_AV_HarvestClaimDesc".Translate(harvestCharge),
                    icon = TexCommand.Install,
                    action = () => ClaimHarvest()
                };
            }
        }

        public override string GetInspectString()
        {
            string baseStr = base.GetInspectString();
            if (!harvestActive && harvestCharge == 0) return baseStr;
            int nextRisk = harvestCharge < MaxHarvestTier ? Mathf.RoundToInt(GetSurgeRisk(harvestCharge + 1) * 100f) : 0;
            string line = "TM_AV_HarvestInspect".Translate(harvestCharge, MaxHarvestTier, nextRisk);
            return string.IsNullOrEmpty(baseStr) ? line : baseStr + "\n" + line;
        }
    }

    public class Building_AstralDirectionFinder : Building
    {
        private int lastScanTick = -60000;
        private const int ScanCooldownTicks = 60000; // 1 in-game day
        private int activeFrontCount;
        private string tileSummary = "—";

        public int ActiveFrontCount => activeFrontCount;
        public string TileSummary => tileSummary;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastScanTick, "lastScanTick", -60000);
            Scribe_Values.Look(ref activeFrontCount, "activeFrontCount", 0);
            Scribe_Values.Look(ref tileSummary, "tileSummary", "—");
        }

        public bool CanScanNow => Find.TickManager != null && (Find.TickManager.TicksGame - lastScanTick >= ScanCooldownTicks);

        public void RunFrontSurvey(bool ignoreCooldown = false)
        {
            if (!Spawned || Map == null) return;
            if (!ignoreCooldown && !CanScanNow)
            {
                Messages.Message("TM_AV_ScanCooldown".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }
            lastScanTick = Find.TickManager?.TicksGame ?? 0;

            var wc = Find.World?.GetComponent<WorldComponent_AetherCurrents>();
            activeFrontCount = wc?.ActiveFronts?.Count ?? 0;
            if (wc != null)
            {
                WorldAetherSample sample = wc.SampleTile(Map.Tile);
                tileSummary = sample.IsConfluence ? "Confluence" : sample.IsDeadZone ? "Dead Zone" : sample.DominantFront.ToString();
            }
            else
            {
                tileSummary = "Calm";
            }

            IntVec3 dropCell = InteractionCell.InBounds(Map) ? InteractionCell : Position;
            string rewardDefName = tileSummary switch
            {
                "Storm" => "TM_ManaCrystal_Wild",
                "Dead Zone" => "TM_ManaCrystal_Void",
                "ImpurityPlume" => "TM_ManaCrystal_Anima",
                _ => "TM_ManaCrystal_Pure"
            };
            ThingDef rewardDef = DefDatabase<ThingDef>.GetNamedSilentFail(rewardDefName);
            if (rewardDef != null)
            {
                Thing crystal = ThingMaker.MakeThing(rewardDef);
                GenPlace.TryPlaceThing(crystal, dropCell, Map, ThingPlaceMode.Near);
            }

            // Optional Elemental-Aether synergy: condense matching elemental crystal if active locally
            TryDropElementalBonus(dropCell);

            // Optional ecosystem synergies: Metamagic, Aether Relics & Academy Insight boost
            float bonusChance = HasNearbyLegacyInsight(Map, Position) ? 0.40f : 0.20f;
            ThingDef relicDef = DefDatabase<ThingDef>.GetNamedSilentFail("TM_AR_SealedRelic");
            ThingDef aspectDef = DefDatabase<ThingDef>.GetNamedSilentFail("TM_MM_UnknownAspect");
            if (relicDef != null && Rand.Chance(bonusChance))
            {
                GenPlace.TryPlaceThing(ThingMaker.MakeThing(relicDef), dropCell, Map, ThingPlaceMode.Near);
                Messages.Message("TM_AV_SurveyFoundRelic".Translate(tileSummary), MessageTypeDefOf.PositiveEvent, false);
            }
            else if (aspectDef != null && Rand.Chance(bonusChance))
            {
                GenPlace.TryPlaceThing(ThingMaker.MakeThing(aspectDef), dropCell, Map, ThingPlaceMode.Near);
                Messages.Message("TM_AV_SurveyFoundAspect".Translate(tileSummary), MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("TM_AV_SurveyComplete".Translate(tileSummary, activeFrontCount), MessageTypeDefOf.PositiveEvent, false);
            }
        }

        private void TryDropElementalBonus(IntVec3 dropCell)
        {
            var solver = MapComponent_AetherFlow.For(Map)?.Solver;
            if (solver == null || !solver.InBounds(Position.x, Position.z)) return;
            LocalAetherCellSample s = solver.SampleIndex(solver.CellToIndex(Position.x, Position.z));
            (string imp, string crystal)[] map =
            {
                ("TM_EA_Impurity_Fire", "TM_EA_Crystal_Fire"),
                ("TM_EA_Impurity_Frost", "TM_EA_Crystal_Frost"),
                ("TM_EA_Impurity_Lightning", "TM_EA_Crystal_Lightning"),
                ("TM_EA_Impurity_Gale", "TM_EA_Crystal_Gale")
            };
            for (int i = 0; i < map.Length; i++)
            {
                int slot = TMAetherImpurityRegistry.GetSlotIndex(map[i].imp);
                if (slot >= 0 && s.GetImpurity(slot) >= 0.15f)
                {
                    ThingDef cd = DefDatabase<ThingDef>.GetNamedSilentFail(map[i].crystal);
                    if (cd != null)
                        GenPlace.TryPlaceThing(ThingMaker.MakeThing(cd), dropCell, Map, ThingPlaceMode.Near);
                    return;
                }
            }
        }

        private static bool HasNearbyLegacyInsight(Map map, IntVec3 pos)
        {
            HediffDef hd = DefDatabase<HediffDef>.GetNamedSilentFail("TM_AAc_LegacyInsightHD");
            if (hd == null || map?.mapPawns == null) return false;
            var pawns = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p != null && !p.Dead && p.Position.DistanceToSquared(pos) <= 36 && p.health?.hediffSet?.HasHediff(hd) == true)
                    return true;
            }
            return false;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos()) yield return g;
            yield return new Command_Action
            {
                defaultLabel = "TM_AV_ScanLabel".Translate(),
                defaultDesc = "TM_AV_ScanDesc".Translate(),
                icon = TexCommand.DesirePower,
                action = () => RunFrontSurvey(false)
            };
        }

        public override string GetInspectString()
        {
            string baseStr = base.GetInspectString();
            string line = "TM_AV_Inspect".Translate(tileSummary, activeFrontCount);
            return string.IsNullOrEmpty(baseStr) ? line : baseStr + "\n" + line;
        }
    }
}
