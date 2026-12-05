using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonistSkillCompare
{
    // 우리 카드 패널을 그리는 동안에만 켜지는 미리보기 컨텍스트
    public static class CardPreview
    {
        public static Pawn pawn;
        public static PawnResult result;
        public static List<GeneDef> genes; // 조합 창에서 고른 유전자 (result 와 같이 켜짐)
    }

    [HarmonyPatch(typeof(SkillUI), nameof(SkillUI.DrawSkill), new[] { typeof(SkillRecord), typeof(Rect), typeof(SkillUI.SkillDrawMode), typeof(string) })]
    public static class Patch_DrawSkill
    {
        static FieldInfo llwField;
        static Texture2D fillTex, posTex, negTex;
        static Color disabledColor = new Color(1f, 1f, 1f, 0.5f);
        static System.Func<SkillRecord, string> getDesc;
        static bool inited, ok;
        static Texture2D redTex, greenTex;

        static void Init()
        {
            inited = true;
            try
            {
                llwField = AccessTools.Field(typeof(SkillUI), "levelLabelWidth");
                fillTex = (Texture2D)AccessTools.Field(typeof(SkillUI), "SkillBarFillTex").GetValue(null);
                posTex = (Texture2D)AccessTools.Field(typeof(SkillUI), "SkillBarAptitudePositiveTex").GetValue(null);
                negTex = (Texture2D)AccessTools.Field(typeof(SkillUI), "SkillBarAptitudeNegativeTex").GetValue(null);
                var f = AccessTools.Field(typeof(SkillUI), "DisabledSkillColor");
                if (f != null) disabledColor = (Color)f.GetValue(null);
                var m = AccessTools.Method(typeof(SkillUI), "GetSkillDescription");
                getDesc = (System.Func<SkillRecord, string>)System.Delegate.CreateDelegate(typeof(System.Func<SkillRecord, string>), m);
                redTex = SolidColorMaterials.NewSolidColorTexture(new Color(1f, 0.25f, 0.25f, 0.35f));
                greenTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.4f, 1f, 0.4f, 0.35f));
                ok = llwField != null && fillTex != null && posTex != null && negTex != null && getDesc != null;
            }
            catch (System.Exception e) { Log.Warning("[ColonistSkillCompare] DrawSkill patch init failed: " + e.Message); ok = false; }
        }

        static string PassionName(Passion p) =>
            (p == Passion.Major ? "XP_PassionMajor" : p == Passion.Minor ? "XP_PassionMinor" : "XP_PassionNone").Translate().ToString();

        public static bool Prefix(SkillRecord skill, Rect holdingRect, SkillUI.SkillDrawMode mode, string tooltipPrefix)
        {
            // 설정에서 끄면 바뀐 줄도 바닐라(다른 모드 패치 포함)가 그린다 — 다른 기술 줄 모드와 겹칠 때용 (2026-12-03)
            if (!ColonistSkillCompareMod.Settings.cardPreview) return true;
            var res = CardPreview.result;
            if (res == null || CardPreview.pawn == null || skill == null || skill.Pawn != CardPreview.pawn || res.pawn != CardPreview.pawn) return true;
            if (!inited) Init();
            if (!ok) return true;
            int idx = CandidateUtil.Skills.IndexOf(skill.def);
            if (idx < 0 || idx >= res.cells.Length) return true;
            var c = res.cells[idx];
            if (c.disabled || (c.levelBefore == c.levelAfter && c.passionBefore == c.passionAfter)) return true;

            bool over = Mouse.IsOver(holdingRect);
            if (over) GUI.DrawTexture(holdingRect, TexUI.HighlightTex);
            Widgets.BeginGroup(holdingRect);
            Text.Anchor = TextAnchor.MiddleLeft;
            float llw = (float)llwField.GetValue(null);
            var rect = new Rect(6f, 0f, llw + 6f, holdingRect.height);
            Widgets.Label(rect, skill.def.skillLabel.CapitalizeFirst());
            var iconR = new Rect(rect.xMax, 0f, 24f, 24f);

            // 열정 아이콘
            Passion shown = c.passionAfter;
            Color iconCol = Color.white;
            if (c.passionAfter == Passion.None && c.passionBefore != Passion.None)
            {
                shown = c.passionBefore;
                iconCol = new Color(1f, 0.3f, 0.3f, 0.45f);
            }
            else if (c.passionAfter > c.passionBefore) iconCol = new Color(0.6f, 1f, 0.6f);
            else if (c.passionAfter < c.passionBefore) iconCol = new Color(1f, 0.6f, 0.6f);
            if (shown != Passion.None)
            {
                GUI.color = iconCol;
                GUI.DrawTexture(iconR, shown == Passion.Major ? SkillUI.PassionMajorIcon : SkillUI.PassionMinorIcon);
                GUI.color = Color.white;
            }

            // 막대
            var bar = new Rect(iconR.xMax, 0f, holdingRect.width - iconR.xMax, holdingRect.height);
            int baseLevel = skill.GetLevel(false);
            int afterApt = c.levelAfter - baseLevel;
            Texture2D tex = fillTex;
            if ((ModsConfig.BiotechActive || ModsConfig.AnomalyActive) && afterApt != 0) tex = afterApt > 0 ? posTex : negTex;
            Widgets.FillableBar(bar, Mathf.Max(0.01f, c.levelAfter / 20f), tex, null, false);
            if (c.levelAfter != c.levelBefore)
            {
                int lo = Mathf.Min(c.levelAfter, c.levelBefore), hi = Mathf.Max(c.levelAfter, c.levelBefore);
                var seg = new Rect(bar.x + bar.width * lo / 20f, bar.y, bar.width * (hi - lo) / 20f, bar.height);
                GUI.DrawTexture(seg, c.levelAfter < c.levelBefore ? redTex : greenTex);
            }

            // 숫자
            var lab = new Rect(iconR.xMax + 4f, 3f, 999f, holdingRect.height - 3f);
            string txt;
            if (c.levelAfter != c.levelBefore)
            {
                var col = c.levelAfter < c.levelBefore ? ColorLibrary.RedReadable : ColorLibrary.BrightGreen;
                txt = c.levelBefore + "→" + c.levelAfter.ToString().Colorize(col);
            }
            else txt = c.levelAfter.ToString();
            GenUI.SetLabelAlign(TextAnchor.MiddleLeft);
            Widgets.Label(lab, txt);
            GenUI.ResetLabelAlign();
            GUI.color = Color.white;
            Widgets.EndGroup();

            if (over)
            {
                string tip = "XP_CardSkillTip".Translate(c.levelBefore, c.levelAfter, PassionName(c.passionBefore), PassionName(c.passionAfter)).ToString();
                if (!string.IsNullOrEmpty(tooltipPrefix)) tip = tooltipPrefix + "\n\n" + tip;
                string text = tip + "\n\n" + getDesc(skill);
                TooltipHandler.TipRegion(holdingRect, new TipSignal(text, skill.def.GetHashCode() * 397945));
            }
            return false;
        }
    }
}
