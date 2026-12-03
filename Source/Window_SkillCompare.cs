using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonistSkillCompare
{
    public class Window_SkillCompare : Window
    {
        internal static readonly Func<Dialog_CreateXenogerm, List<GeneDef>> getSelected =
            (Func<Dialog_CreateXenogerm, List<GeneDef>>)Delegate.CreateDelegate(
                typeof(Func<Dialog_CreateXenogerm, List<GeneDef>>),
                AccessTools.PropertyGetter(typeof(Dialog_CreateXenogerm), "SelectedGenes"));

        const float RowH = 28f, HeaderH = 34f;
        const float ColX = 24f, ColName = 110f, ColAge = 46f, ColTraits = 86f, ColXeno = 130f, ColSkill = 54f, ColLost = 90f;

        readonly Dialog_CreateXenogerm dialog;
        bool Overview => dialog == null;

        public static Window_SkillCompare FindOpen(bool overview) =>
            Verse.Find.WindowStack.Windows.OfType<Window_SkillCompare>().FirstOrDefault(w => w.Overview == overview);
        Vector2 scroll;
        int sortKey = 2; // -: 0 name, 1 age, 2 lost, 100+i skill
        bool sortAsc = true;
        List<SkillDef> skills;
        List<GeneDef> selected = new List<GeneDef>();
        int geneHash;
        string summary = "";
        float summaryH;
        TraitDef tough, nimble;

        public override Vector2 InitialSize => Overview
            ? new Vector2(Mathf.Min(1100f, UI.screenWidth / 2f - 10f), Mathf.Max(300f, UI.screenHeight * 0.45f))
            : new Vector2(Mathf.Min(1100f, UI.screenWidth - 40f), Mathf.Max(300f, UI.screenHeight * 0.4f));

        List<PawnResult> rows;

        string ExKey(Pawn p) => CandidateUtil.ExKey(p);

        public Window_SkillCompare(Dialog_CreateXenogerm dialog)
        {
            this.dialog = dialog;
            if (dialog == null) sortKey = 0;
            doCloseX = true;
            draggable = true;
            resizeable = true;
            preventCameraMotion = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
            forcePause = false;
            doCloseButton = false;
            closeOnAccept = false;
            closeOnCancel = false;
            layer = WindowLayer.SubSuper;
            Traverse.Create(this).Field("resizer").SetValue(new WindowResizer { minWindowSize = new Vector2(600f, 250f) });
            skills = DefDatabase<SkillDef>.AllDefsListForReading.OrderBy(s => s.listOrder).ToList();
            tough = DefDatabase<TraitDef>.GetNamedSilentFail("Tough");
            nimble = DefDatabase<TraitDef>.GetNamedSilentFail("Nimble");
        }

        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            var st = ColonistSkillCompareMod.Settings;
            float sx = Overview ? st.ovX : st.winX, sy = Overview ? st.ovY : st.winY;
            float sw = Overview ? st.ovW : st.winW, sh = Overview ? st.ovH : st.winH;
            if (sw >= 600f && sh >= 250f && sx >= 0f && sy >= 0f && sx + sw <= UI.screenWidth && sy + sh <= UI.screenHeight)
            {
                windowRect = new Rect(sx, sy, sw, sh);
                return;
            }
            windowRect.x = Overview ? UI.screenWidth - windowRect.width - 10f : Mathf.Max(0f, (UI.screenWidth - windowRect.width) / 2f);
            windowRect.y = Mathf.Max(0f, UI.screenHeight - windowRect.height - 70f);
        }

        public override void PostClose()
        {
            var st = ColonistSkillCompareMod.Settings;
            if (Overview) { st.ovX = windowRect.x; st.ovY = windowRect.y; st.ovW = windowRect.width; st.ovH = windowRect.height; }
            else { st.winX = windowRect.x; st.winY = windowRect.y; st.winW = windowRect.width; st.winH = windowRect.height; }
            st.Write();
            GeneImpact.ClearCache();
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            if (Overview) { if (Verse.Find.WindowStack.WindowOfType<MainTabWindow_Work>() == null) Close(); }
            else if (!Verse.Find.WindowStack.IsOpen(dialog)) Close();
        }

        void RefreshSelected()
        {
            if (Overview) return;
            var cur = getSelected(dialog);
            int h = GeneImpact.HashOf(cur);
            if (h == geneHash && selected.Count == cur.Count) return;
            geneHash = h;
            selected = new List<GeneDef>(cur);
            summary = BuildSummary();
        }

        string BuildSummary()
        {
            var parts = new List<string>();
            foreach (var sd in skills)
            {
                int apt = 0;
                var seen = new List<GeneDef>();
                foreach (var g in selected)
                {
                    if (seen.Any(x => g.ConflictsWith(x))) continue;
                    seen.Add(g);
                    apt += g.AptitudeFor(sd);
                }
                PassionMod.PassionModType? mod = null;
                foreach (var g in seen)
                    if (g.passionMod != null && g.passionMod.skill == sd)
                    {
                        if (g.passionMod.modType == PassionMod.PassionModType.DropAll) mod = PassionMod.PassionModType.DropAll;
                        else if (mod == null) mod = g.passionMod.modType;
                    }
                if (apt == 0 && (mod == null || mod == PassionMod.PassionModType.None)) continue;
                var sb = new StringBuilder(sd.LabelCap.ToString()).Append(": ");
                var det = new List<string>();
                if (apt != 0)
                {
                    string word = apt <= -6 ? "XP_AptAwful".Translate().ToString() : apt < 0 ? "XP_AptPoor".Translate().ToString()
                        : apt >= 6 ? "XP_AptGreat".Translate().ToString() : "XP_AptGood".Translate().ToString();
                    det.Add(word + " (" + apt.ToStringWithSign() + ")");
                }
                if (mod == PassionMod.PassionModType.DropAll) det.Add("XP_DropsPassion".Translate().Colorize(ColorLibrary.RedReadable).ToString());
                else if (mod == PassionMod.PassionModType.AddOneLevel) det.Add("XP_AddsPassion".Translate().Colorize(ColorLibrary.Green).ToString());
                sb.Append(string.Join(", ", det));
                parts.Add(sb.ToString());
            }
            return parts.Count == 0 ? "XP_SummaryNone".Translate().ToString()
                : "XP_Summary".Translate(string.Join(" / ", parts)).ToString();
        }

        IEnumerable<Pawn> Candidates() => CandidateUtil.Candidates(Overview);

        bool IsTN(Pawn p) => p.story?.traits != null &&
            ((tough != null && p.story.traits.HasTrait(tough)) || (nimble != null && p.story.traits.HasTrait(nimble)));

        List<PawnResult> BuildRows()
        {
            var rows = Candidates().Select(p => GeneImpact.Get(p, selected, geneHash, skills)).ToList();
            int dir = sortAsc ? 1 : -1;
            Func<PawnResult, int> tn = r => IsTN(r.pawn) ? 0 : 1;
            Func<PawnResult, float> age = r => -r.pawn.ageTracker.AgeBiologicalYearsFloat;
            IOrderedEnumerable<PawnResult> q;
            if (sortKey == 0) q = Dir(rows, r => r.pawn.LabelShort, dir);
            else if (sortKey == 1) q = Dir(rows, r => r.pawn.ageTracker.AgeBiologicalYearsFloat, dir);
            else if (sortKey >= 100)
            {
                int i = sortKey - 100;
                q = Dir(rows, r => r.cells[i].disabled ? -1 : r.cells[i].levelAfter, -dir); // 기본(첫 클릭)은 높은 순
            }
            else q = Dir(rows, r => r.passionsLost, dir);
            if (sortKey != 2) q = q.ThenBy(r => r.passionsLost);
            return q.ThenBy(tn).ThenBy(age).ToList();
        }

        static IOrderedEnumerable<T> Dir<T, K>(IEnumerable<T> src, Func<T, K> key, int dir) =>
            dir > 0 ? src.OrderBy(key) : src.OrderByDescending(key);

        void SortHeader(Rect r, string label, int key, string tip = null)
        {
            bool active = sortKey == key;
            if (active) Widgets.DrawHighlight(r);
            else if (Mouse.IsOver(r)) Widgets.DrawLightHighlight(r);
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.Font = GameFont.Tiny;
            string l = label;
            if (active) l += (sortAsc == (key < 100) ? " ^" : " v");
            Widgets.Label(r, l);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            if (tip != null) TooltipHandler.TipRegion(r, tip);
            if (Widgets.ButtonInvisible(r))
            {
                if (sortKey == key) sortAsc = !sortAsc;
                else { sortKey = key; sortAsc = true; }
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            RefreshSelected();
            var s = ColonistSkillCompareMod.Settings;

            Text.Font = GameFont.Small;
            Rect title = new Rect(inRect.x, inRect.y, inRect.width - 30f, 26f);
            Widgets.Label(title, (Overview ? "XP_SkillTableTitle" : "XP_WindowTitle").Translate());

            // 필터
            float y = inRect.y + 28f;
            float x = inRect.x;
            if (!Overview)
            {
                DoCheck(ref x, y, "XP_Age20".Translate(), ref s.age20);
                DoCheck(ref x, y, "XP_BaselineOnly".Translate(), ref s.baselineOnly);
            }
            DoCheck(ref x, y, "XP_ShowExcluded".Translate(), ref s.showExcluded);
            y += 28f;

            // 요약
            if (!Overview)
            {
                summaryH = Text.CalcHeight(summary, inRect.width);
                Widgets.Label(new Rect(inRect.x, y, inRect.width, summaryH), summary);
                y += summaryH + 4f;
            }

            // 표
            float totalW = ColX + ColName + ColAge + ColTraits + ColXeno + ColSkill * skills.Count + (Overview ? 0f : ColLost);
            Rect headerR = new Rect(inRect.x, y, inRect.width, HeaderH);
            Rect bodyR = new Rect(inRect.x, y + HeaderH, inRect.width, inRect.yMax - y - HeaderH);

            if (rows == null || Event.current.type == EventType.Layout) rows = BuildRows();

            GUI.BeginGroup(headerR);
            float hx = -scroll.x;
            hx += ColX;
            SortHeader(new Rect(hx, 0, ColName, HeaderH), "XP_ColName".Translate(), 0); hx += ColName;
            SortHeader(new Rect(hx, 0, ColAge, HeaderH), "XP_ColAge".Translate(), 1); hx += ColAge;
            Text.Anchor = TextAnchor.MiddleCenter; Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(hx, 0, ColTraits, HeaderH), "XP_ColTraits".Translate()); hx += ColTraits;
            Widgets.Label(new Rect(hx, 0, ColXeno, HeaderH), "XP_ColXeno".Translate()); hx += ColXeno;
            Text.Font = GameFont.Small; Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Tiny;
            for (int i = 0; i < skills.Count; i++)
            {
                string lab = skills[i].skillLabel.NullOrEmpty() ? skills[i].LabelCap.ToString() : skills[i].skillLabel.CapitalizeFirst();
                SortHeader(new Rect(hx, 0, ColSkill, HeaderH), lab.Truncate(ColSkill - 2f), 100 + i, skills[i].LabelCap);
                hx += ColSkill;
            }
            Text.Font = GameFont.Small;
            if (!Overview) SortHeader(new Rect(hx, 0, ColLost, HeaderH), "XP_ColLost".Translate(), 2, "XP_LostTip".Translate());
            GUI.EndGroup();

            if (bodyR.height < RowH) return;
            if (rows.Count == 0)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(bodyR, "XP_NoColonists".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                return;
            }

            Rect view = new Rect(0, 0, Mathf.Max(totalW, bodyR.width - 16f), rows.Count * RowH);
            Widgets.BeginScrollView(bodyR, ref scroll, view);
            float vTop = scroll.y, vBot = scroll.y + bodyR.height;
            for (int ri = 0; ri < rows.Count; ri++)
            {
                float ry = ri * RowH;
                if (ry + RowH < vTop || ry > vBot) continue;
                DrawRow(new Rect(0, ry, view.width, RowH), rows[ri], ri);
            }
            Widgets.EndScrollView();
        }

        void DoCheck(ref float x, float y, string label, ref bool val)
        {
            float w = Text.CalcSize(label).x + 34f;
            Widgets.CheckboxLabeled(new Rect(x, y, w, 24f), label, ref val);
            x += w + 12f;
        }

        void DrawRow(Rect row, PawnResult r, int index)
        {
            var s = ColonistSkillCompareMod.Settings;
            Pawn p = r.pawn;
            string id = ExKey(p);
            bool excluded = s.excluded.Contains(id);
            if (index % 2 == 0) Widgets.DrawLightHighlight(row);
            var prevCol = GUI.color;
            if (excluded) GUI.color = new Color(1f, 1f, 1f, 0.45f);

            float x = row.x;
            // 제외 토글
            Rect xr = new Rect(x + 2f, row.y + 4f, 20f, 20f);
            if (Widgets.ButtonText(xr, excluded ? "+" : "x", drawBackground: true))
            {
                if (excluded) s.excluded.Remove(id); else s.excluded.Add(id);
                s.Write();
            }
            TooltipHandler.TipRegion(xr, excluded ? "XP_IncludeTip".Translate() : "XP_ExcludeTip".Translate());
            x += ColX;

            // 이름
            Rect nr = new Rect(x, row.y, ColName, RowH);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(nr, p.LabelShort.Truncate(ColName - 4f));
            Text.Anchor = TextAnchor.UpperLeft;
            if (Mouse.IsOver(nr)) Widgets.DrawHighlight(nr);
            TooltipHandler.TipRegion(nr, "XP_NameTip".Translate());
            if (Widgets.ButtonInvisible(nr))
            {
                // 유전자 모드: 카드를 이 사람으로. 작업 탭: 선택하면 카드가 따라감(카메라 이동 포함)
                if (Overview) { if (p.Spawned) CameraJumper.TryJumpAndSelect(p); Window_PawnCardPanel.Show(p, null); }
                else Window_PawnCardPanel.Show(p, dialog);
            }
            x += ColName;

            // 나이
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(x, row.y, ColAge, RowH), p.ageTracker.AgeBiologicalYearsFloat.ToString("F1"));
            x += ColAge;

            // 특성 태그
            DrawTraits(new Rect(x, row.y, ColTraits, RowH), p);
            x += ColTraits;

            // 제노타입
            int xc = p.genes.Xenogenes.Count;
            Rect xt = new Rect(x, row.y, ColXeno, RowH);
            Text.Font = GameFont.Tiny;
            string xl = p.genes.XenotypeLabelCap.Truncate(ColXeno - 30f) + (xc > 0 ? " [" + xc + "]" : "");
            Text.Anchor = TextAnchor.MiddleCenter;
            if (xc > 0) GUI.color = excluded ? GUI.color : new Color(1f, 0.8f, 0.6f);
            Widgets.Label(xt, xl);
            GUI.color = excluded ? new Color(1f, 1f, 1f, 0.45f) : prevCol;
            Text.Font = GameFont.Small;
            TooltipHandler.TipRegion(xt, p.genes.XenotypeLabelCap + (xc > 0 && !Overview
                ? "\n\n" + "XP_XenogenesReplaced".Translate(xc).Colorize(ColorLibrary.RedReadable) : ""));
            x += ColXeno;

            // 기술
            for (int i = 0; i < skills.Count; i++)
            {
                DrawCell(new Rect(x, row.y, ColSkill, RowH), skills[i], r.cells[i]);
                x += ColSkill;
            }

            if (Overview) { Text.Anchor = TextAnchor.UpperLeft; GUI.color = prevCol; return; }
            // 열정 손실
            Rect lr = new Rect(x, row.y, ColLost, RowH);
            string lt = r.passionsLost.ToString();
            if (r.levelDeltaPassionate != 0) lt += " (" + r.levelDeltaPassionate.ToStringWithSign() + ")";
            Text.Anchor = TextAnchor.MiddleCenter;
            var save = GUI.color;
            if (!excluded) GUI.color = r.passionsLost == 0 ? ColorLibrary.Green : ColorLibrary.RedReadable;
            Widgets.Label(lr, lt);
            GUI.color = save;
            TooltipHandler.TipRegion(lr, "XP_LostTip".Translate());

            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = prevCol;
        }

        void DrawTraits(Rect r, Pawn p)
        {
            var traits = p.story?.traits;
            if (traits == null) return;
            float x = r.x + 2f;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            void Tag(TraitDef d, string key, Color c)
            {
                if (d == null || !traits.HasTrait(d)) return;
                string t = key.Translate();
                float w = Text.CalcSize(t).x + 4f;
                var prev = GUI.color;
                GUI.color = c;
                Widgets.Label(new Rect(x, r.y, w, r.height), t);
                GUI.color = prev;
                x += w + 2f;
            }
            Tag(tough, "XP_Tough", new Color(1f, 0.55f, 0.45f));
            Tag(nimble, "XP_Nimble", new Color(0.55f, 0.85f, 1f));
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            string tip = "XP_Traits".Translate() + ":\n" + string.Join("\n", traits.allTraits.Select(t => t.LabelCap.ToString()));
            TooltipHandler.TipRegion(r, tip);
        }

        static string PassionLabel(Passion p) => p == Passion.Major ? "XP_PassionMajor".Translate().ToString()
            : p == Passion.Minor ? "XP_PassionMinor".Translate().ToString() : "XP_PassionNone".Translate().ToString();

        void DrawCell(Rect r, SkillDef sd, SkillCell c)
        {
            if (c.disabled)
            {
                var prev = GUI.color;
                GUI.color = Color.grey;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(r, "-");
                GUI.color = prev;
                TooltipHandler.TipRegion(r, sd.LabelCap + ": " + "XP_Disabled".Translate());
                return;
            }
            if (c.PassionLost) Widgets.DrawBoxSolid(r.ContractedBy(1f), new Color(0.85f, 0.15f, 0.15f, 0.30f));
            else if (c.PassionGained) Widgets.DrawBoxSolid(r.ContractedBy(1f), new Color(0.2f, 0.75f, 0.2f, 0.28f));

            Color lc = c.levelAfter < c.levelBefore ? ColorLibrary.RedReadable : c.levelAfter > c.levelBefore ? ColorLibrary.Green : Color.white;
            var old = GUI.color;
            GUI.color = new Color(lc.r, lc.g, lc.b, old.a);
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(new Rect(r.x, r.y, 26f, r.height), c.levelAfter.ToString());
            GUI.color = old;
            Text.Anchor = TextAnchor.UpperLeft;
            if (c.passionAfter != Passion.None)
            {
                Texture2D icon = c.passionAfter == Passion.Major ? SkillUI.PassionMajorIcon : SkillUI.PassionMinorIcon;
                GUI.DrawTexture(new Rect(r.x + 28f, r.y + 2f, 24f, 24f), icon);
            }
            string tip = sd.LabelCap + "\n" + "XP_Before".Translate() + ": " + "XP_Level".Translate(c.levelBefore) + " (" + PassionLabel(c.passionBefore)
                + ")\n→ " + "XP_After".Translate() + ": " + "XP_Level".Translate(c.levelAfter) + " (" + PassionLabel(c.passionAfter) + ")";
            TooltipHandler.TipRegion(r, tip);
        }
    }
}
