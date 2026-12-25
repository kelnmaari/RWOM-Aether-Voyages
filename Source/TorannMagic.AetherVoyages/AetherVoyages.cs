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

            // Optional ecosystem synergies: Metamagic & Aether Relics
            ThingDef relicDef = DefDatabase<ThingDef>.GetNamedSilentFail("TM_AR_SealedRelic");
            ThingDef aspectDef = DefDatabase<ThingDef>.GetNamedSilentFail("TM_MM_UnknownAspect");
            if (relicDef != null && Rand.Chance(0.20f))
            {
                GenPlace.TryPlaceThing(ThingMaker.MakeThing(relicDef), dropCell, Map, ThingPlaceMode.Near);
                Messages.Message("TM_AV_SurveyFoundRelic".Translate(tileSummary), MessageTypeDefOf.PositiveEvent, false);
            }
            else if (aspectDef != null && Rand.Chance(0.20f))
            {
                GenPlace.TryPlaceThing(ThingMaker.MakeThing(aspectDef), dropCell, Map, ThingPlaceMode.Near);
                Messages.Message("TM_AV_SurveyFoundAspect".Translate(tileSummary), MessageTypeDefOf.PositiveEvent, false);
            }
            else
            {
                Messages.Message("TM_AV_SurveyComplete".Translate(tileSummary, activeFrontCount), MessageTypeDefOf.PositiveEvent, false);
            }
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
