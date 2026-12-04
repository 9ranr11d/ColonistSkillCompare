using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonistSkillCompare
{
    public class ColonistSkillCompareSettings : ModSettings
    {
        public bool age20 = true;
        public bool baselineOnly = false;
        public bool showExcluded = false;
        public HashSet<string> excluded = new HashSet<string>();
        public float winX, winY, winW, winH;
        public float ovX, ovY, ovW, ovH;
        public bool autoOpenCard = true;
        public bool cardPreview = true;
        public float cardX = -1f, cardY = -1f;
        public float cardOvX = -1f, cardOvY = -1f;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref age20, "age20", true);
            Scribe_Values.Look(ref baselineOnly, "baselineOnly", false);
            Scribe_Values.Look(ref showExcluded, "showExcluded", false);
            Scribe_Values.Look(ref winX, "winX", 0f);
            Scribe_Values.Look(ref winY, "winY", 0f);
            Scribe_Values.Look(ref winW, "winW", 0f);
            Scribe_Values.Look(ref winH, "winH", 0f);
            Scribe_Values.Look(ref ovX, "ovX", 0f);
            Scribe_Values.Look(ref ovY, "ovY", 0f);
            Scribe_Values.Look(ref ovW, "ovW", 0f);
            Scribe_Values.Look(ref ovH, "ovH", 0f);
            Scribe_Values.Look(ref autoOpenCard, "autoOpenCard", true);
            Scribe_Values.Look(ref cardPreview, "cardPreview", true);
            Scribe_Values.Look(ref cardX, "cardX", -1f);
            Scribe_Values.Look(ref cardY, "cardY", -1f);
            Scribe_Values.Look(ref cardOvX, "cardOvX", -1f);
            Scribe_Values.Look(ref cardOvY, "cardOvY", -1f);
            Scribe_Collections.Look(ref excluded, "excluded", LookMode.Value);
            if (excluded == null) excluded = new HashSet<string>();
        }
    }

    public class ColonistSkillCompareMod : Mod
    {
        public static ColonistSkillCompareSettings Settings;

        public ColonistSkillCompareMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<ColonistSkillCompareSettings>();
            new Harmony("9ranr11d.ColonistSkillCompare").PatchAll(System.Reflection.Assembly.GetExecutingAssembly());
        }

        public override string SettingsCategory() => "XP_ModName".Translate();

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var l = new Listing_Standard();
            l.Begin(inRect);
            l.CheckboxLabeled("XP_AutoOpenCard".Translate(), ref Settings.autoOpenCard, "XP_AutoOpenCardTip".Translate());
            l.CheckboxLabeled("XP_CardPreview".Translate(), ref Settings.cardPreview, "XP_CardPreviewTip".Translate());
            l.End();
        }
    }

    [HarmonyPatch(typeof(Dialog_CreateXenogerm), "DoBottomButtons")]
    public static class Patch_DoBottomButtons
    {
        public static void Postfix(Dialog_CreateXenogerm __instance, Rect rect)
        {
            // 버튼 하나 "정착민 비교" = 한 명씩 보는 정착민 카드. 조합기에선 전원 표를 안 연다 (2026-12-03 사용자: 표는 필요 없음)
            var r = new Rect(rect.x + 150f + 10f, rect.y, 150f, 38f);
            if (Widgets.ButtonText(r, "XP_OpenCompare".Translate())) CompareWindows.Toggle(__instance);
        }
    }

    public static class CompareWindows
    {
        public static void Toggle(Dialog_CreateXenogerm dialog)
        {
            bool overview = dialog == null;
            // 전원 표는 어디서도 안 연다 — 카드만 (2026-12-03 사용자 "카드만 남겨"). 예전에 열린 표가 있으면 같이 닫는다
            var table = Window_SkillCompare.FindOpen(overview);
            var card = Window_PawnCardPanel.FindOpen(overview);
            if (table != null || card != null) { table?.Close(); card?.Close(); return; }
            Open(dialog);
        }

        public static void Open(Dialog_CreateXenogerm dialog)
        {
            bool overview = dialog == null;
            if (Window_PawnCardPanel.FindOpen(overview) == null) Find.WindowStack.Add(new Window_PawnCardPanel(dialog));
        }
    }

    // Dialog_CreateXenogerm 이 PostOpen 을 직접 override 하므로 거기에 건다.
    [HarmonyPatch(typeof(Dialog_CreateXenogerm), nameof(Dialog_CreateXenogerm.PostOpen))]
    public static class Patch_PostOpen
    {
        public static void Postfix(Dialog_CreateXenogerm __instance)
        {
            if (!ColonistSkillCompareMod.Settings.autoOpenCard) return;
            CompareWindows.Open(__instance);
        }
    }

    [HarmonyPatch(typeof(MainTabWindow_Work), nameof(MainTabWindow_Work.DoWindowContents))]
    public static class Patch_WorkTab
    {
        public static void Postfix(Rect rect)
        {
            if (Event.current.type == EventType.Layout) return;
            var r = new Rect(rect.xMax - 150f - 5f, rect.y + 5f, 150f, 30f);
            if (Widgets.ButtonText(r, "XP_OpenCard".Translate())) CompareWindows.Toggle(null);
        }
    }

    public class SkillCell
    {
        public bool disabled;
        public int levelBefore, levelAfter;
        public Passion passionBefore, passionAfter;
        public bool PassionLost => passionAfter < passionBefore;
        public bool PassionGained => passionAfter > passionBefore;
    }

    public class PawnResult
    {
        public Pawn pawn;
        public SkillCell[] cells;
        public int passionsLost;
        public int levelDeltaPassionate;
        public int stamp;
        public int geneHash;
    }

    public static class GeneImpact
    {
        static readonly Dictionary<Pawn, PawnResult> cache = new Dictionary<Pawn, PawnResult>();

        public static int HashOf(List<GeneDef> genes)
        {
            int h = 17;
            for (int i = 0; i < genes.Count; i++) h = h * 31 + genes[i].shortHash;
            return h;
        }

        // 같은 프레임 안(및 30프레임 이내)에는 재계산하지 않는다.
        public static PawnResult Get(Pawn pawn, List<GeneDef> selected, int hash, List<SkillDef> skills)
        {
            int stamp = Time.frameCount / 30;
            if (cache.TryGetValue(pawn, out var r) && r.geneHash == hash && r.stamp == stamp && r.cells.Length == skills.Count) return r;
            r = Compute(pawn, selected, skills);
            r.geneHash = hash;
            r.stamp = stamp;
            cache[pawn] = r;
            return r;
        }

        public static void ClearCache() => cache.Clear();

        // 순수 함수: 제거 시 열정 (Gene.NewPassionForOnRemoval 과 동일 논리)
        public static Passion PassionOnRemoval(Gene g, Passion current)
        {
            var pm = g.def.passionMod;
            if (pm == null) return current;
            switch (pm.modType)
            {
                case PassionMod.PassionModType.AddOneLevel:
                    if (current == Passion.Major) return Passion.Minor;
                    if (current == Passion.Minor) return Passion.None;
                    break;
                case PassionMod.PassionModType.DropAll:
                    if (g.passionPreAdd.HasValue) return g.passionPreAdd.Value;
                    return current;
            }
            return current;
        }

        // 순수 함수: 추가 시 열정 (PassionMod.NewPassionFor 와 동일 논리)
        public static Passion PassionOnAdd(PassionMod pm, Passion current)
        {
            switch (pm.modType)
            {
                case PassionMod.PassionModType.AddOneLevel:
                    if (current == Passion.None) return Passion.Minor;
                    if (current == Passion.Minor) return Passion.Major;
                    break;
                case PassionMod.PassionModType.DropAll:
                    return Passion.None;
            }
            return current;
        }

        static bool AgeOk(GeneDef d, Pawn p) => (float)p.ageTracker.AgeBiologicalYears >= d.minAgeActive;

        static PawnResult Compute(Pawn pawn, List<GeneDef> selected, List<SkillDef> skills)
        {
            var res = new PawnResult { pawn = pawn, cells = new SkillCell[skills.Count] };
            var tracker = pawn.genes;
            var xenos = tracker.Xenogenes;

            // 새 유전자 집합: 새 이종 유전자와 충돌하지 않는 내인성 유전자 + 새 이종 유전자(충돌 시 앞의 것만)
            var newXenos = new List<GeneDef>();
            foreach (var d in selected)
            {
                bool conflict = false;
                for (int i = 0; i < newXenos.Count; i++) if (d.ConflictsWith(newXenos[i])) { conflict = true; break; }
                if (!conflict) newXenos.Add(d);
            }
            var newAll = new List<GeneDef>();
            foreach (var e in tracker.Endogenes)
            {
                // 이종 유전자에 의해 덮여 있던 내인성은 교체 후 되살아남
                if (e.Overridden && !xenos.Contains(e.overriddenByGene)) continue;
                bool overridden = false;
                for (int i = 0; i < newXenos.Count; i++) if (newXenos[i].ConflictsWith(e.def)) { overridden = true; break; }
                if (!overridden) newAll.Add(e.def);
            }
            newAll.AddRange(newXenos);

            for (int si = 0; si < skills.Count; si++)
            {
                var sd = skills[si];
                var cell = new SkillCell();
                res.cells[si] = cell;
                var rec = pawn.skills.GetSkill(sd);
                if (rec == null || rec.TotallyDisabled) { cell.disabled = true; continue; }

                int curGene = 0;
                foreach (var g in tracker.GenesListForReading) if (g.Active) curGene += g.def.AptitudeFor(sd);
                int newGene = 0;
                foreach (var d in newAll) if (AgeOk(d, pawn)) newGene += d.AptitudeFor(sd);

                int baseLevel = rec.GetLevel(false);
                cell.levelBefore = rec.GetLevel(true);
                cell.levelAfter = Mathf.Clamp(baseLevel + (rec.Aptitude - curGene) + newGene, 0, 20);

                Passion p = rec.passion;
                cell.passionBefore = p;
                for (int i = xenos.Count - 1; i >= 0; i--)
                {
                    var pm = xenos[i].def.passionMod;
                    if (pm != null && pm.skill == sd) p = PassionOnRemoval(xenos[i], p);
                }
                foreach (var d in newXenos)
                {
                    var pm = d.passionMod;
                    if (pm != null && pm.skill == sd) p = PassionOnAdd(pm, p);
                }
                cell.passionAfter = p;

                // 열정 손실 = 잃는 불 개수(쌍불→없음 2, 불 하나→없음·쌍불→하나 1). 2026-12-03 사용자 "불 개수로"
                if (cell.PassionLost) res.passionsLost += (int)cell.passionBefore - (int)cell.passionAfter;
                if (cell.passionAfter != Passion.None) res.levelDeltaPassionate += cell.levelAfter - cell.levelBefore;
            }
            return res;
        }
    }
}
