using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonistSkillCompare
{
    // 비교 표와 카드 패널이 같이 쓰는 후보 목록 로직
    public static class CandidateUtil
    {
        static List<SkillDef> skills;
        static TraitDef tough, nimble;

        public static List<SkillDef> Skills => skills ?? (skills = DefDatabase<SkillDef>.AllDefsListForReading.OrderBy(s => s.listOrder).ToList());

        public static string ExKey(Pawn p) => Find.World.info.persistentRandomValue + "|" + p.GetUniqueLoadID();

        public static IEnumerable<Pawn> Candidates(bool overview)
        {
            var s = ColonistSkillCompareMod.Settings;
            List<Pawn> all = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists;
            foreach (var p in all)
            {
                if (p == null || p.Destroyed || !p.RaceProps.Humanlike || p.skills == null || p.genes == null) continue;
                bool ex = s.excluded.Contains(ExKey(p));
                if (ex && !s.showExcluded) continue;
                if (p.DevelopmentalStage.Baby()) continue;
                if (!overview && s.baselineOnly && p.genes.Xenogenes.Count > 0) continue;
                yield return p;
            }
        }

        public static bool IsTN(Pawn p)
        {
            if (tough == null) tough = DefDatabase<TraitDef>.GetNamedSilentFail("Tough");
            if (nimble == null) nimble = DefDatabase<TraitDef>.GetNamedSilentFail("Nimble");
            return p.story?.traits != null &&
                ((tough != null && p.story.traits.HasTrait(tough)) || (nimble != null && p.story.traits.HasTrait(nimble)));
        }

        // 카드 목록 순서 = 화면 위 정착민 막대(초상화) 순서. 막대에 없는 사람(카라반 등)은 뒤에 이름순
        public static List<Pawn> BarOrder(IEnumerable<Pawn> pawns)
        {
            var bar = Verse.Find.ColonistBar?.GetColonistsInOrder();
            var idx = new Dictionary<Pawn, int>();
            if (bar != null) for (int i = 0; i < bar.Count; i++) if (!idx.ContainsKey(bar[i])) idx[bar[i]] = i;
            return pawns.OrderBy(p => idx.TryGetValue(p, out int i) ? i : int.MaxValue).ThenBy(p => p.LabelShort).ToList();
        }

        public static List<PawnResult> Ranked(List<GeneDef> selected, int hash)
        {
            return BarOrder(Candidates(false)).Select(p => GeneImpact.Get(p, selected, hash, Skills)).ToList();
        }
    }

    public class Window_PawnCardPanel : Window
    {
        const float HeaderH = 34f;
        static Pawn chosen;
        static bool errLogged;

        readonly Dialog_CreateXenogerm dialog;
        Pawn pawn;
        List<PawnResult> rows;
        List<GeneDef> selected = new List<GeneDef>();
        int geneHash;
        PawnResult current;
        Vector2 autoPos;

        bool Overview => dialog == null;
        Pawn lastFollowed;

        // 비교 표에서 이름을 누르면 카드를 그 사람으로(닫혀 있으면 연다)
        public static void Show(Pawn p, Dialog_CreateXenogerm dialog)
        {
            chosen = p;
            var w = FindOpen(dialog == null);
            if (w == null) Verse.Find.WindowStack.Add(new Window_PawnCardPanel(dialog));
            else w.Rebuild();
        }

        public static Window_PawnCardPanel FindOpen(bool overview) =>
            Verse.Find.WindowStack.Windows.OfType<Window_PawnCardPanel>().FirstOrDefault(w => w.Overview == overview);

        public Window_PawnCardPanel(Dialog_CreateXenogerm dialog)
        {
            this.dialog = dialog;
            layer = WindowLayer.SubSuper;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;
            preventCameraMotion = false;
            doCloseX = true;
            draggable = true;
            forcePause = false;
            doWindowBackground = true;
            doCloseButton = false;
            closeOnAccept = false;
            closeOnCancel = false;
            RefreshSelected();
            Rebuild();
        }

        Vector2 CardSize => pawn != null ? CharacterCardUtility.PawnCardSize(pawn) : new Vector2(CharacterCardUtility.BasePawnCardSize.x, 40f);

        float WantedHeight => Margin * 2f + HeaderH + 2f + CardSize.y;
        float WantedWidth => CardSize.x + Margin * 2f;

        public override Vector2 InitialSize => new Vector2(WantedWidth, WantedHeight + 44f);

        protected override void SetInitialSizeAndPosition()
        {
            float w = WantedWidth, h = WantedHeight + 44f;
            var st = ColonistSkillCompareMod.Settings;
            float sx = Overview ? st.cardOvX : st.cardX, sy = Overview ? st.cardOvY : st.cardY;
            if (sx >= 0f && sy >= 0f && sx + w <= UI.screenWidth && sy + h <= UI.screenHeight)
            {
                windowRect = new Rect(sx, sy, w, h);
                autoPos = new Vector2(-1f, -1f);
                return;
            }
            if (Overview)
            {
                float ox = Mathf.Max(0f, UI.screenWidth - w - 10f);
                float oy = Mathf.Min(40f, Mathf.Max(0f, UI.screenHeight - h));
                windowRect = new Rect(ox, oy, w, h);
                autoPos = new Vector2(ox, oy);
                return;
            }
            const float dlgW = 1016f;
            float free = (UI.screenWidth - dlgW) / 2f;
            float x;
            if (free >= w) x = (UI.screenWidth + dlgW) / 2f + 4f;
            else x = UI.screenWidth - w; // 좌우 모두 모자라면 오른쪽 끝에 겹쳐 둔다(표시: 겹침)
            float y = Mathf.Min(40f, Mathf.Max(0f, UI.screenHeight - h));
            windowRect = new Rect(x, y, w, h);
            autoPos = new Vector2(x, y);
        }

        public override void PostClose()
        {
            var st = ColonistSkillCompareMod.Settings;
            // 사용자가 옮긴 경우에만 위치를 저장한다(자동 배치는 매번 다시 계산)
            if (Mathf.Abs(windowRect.x - autoPos.x) > 0.5f || Mathf.Abs(windowRect.y - autoPos.y) > 0.5f)
            {
                if (Overview) { st.cardOvX = windowRect.x; st.cardOvY = windowRect.y; }
                else { st.cardX = windowRect.x; st.cardY = windowRect.y; }
                st.Write();
            }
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
            var cur = Window_SkillCompare.getSelected(dialog);
            int h = GeneImpact.HashOf(cur);
            if (h == geneHash && selected.Count == cur.Count) return;
            geneHash = h;
            selected = new List<GeneDef>(cur);
        }

        void Rebuild()
        {
            RefreshSelected();
            if (Overview)
            {
                rows = CandidateUtil.BarOrder(CandidateUtil.Candidates(true)
                    .Where(p => !ColonistSkillCompareMod.Settings.excluded.Contains(CandidateUtil.ExKey(p))))
                    .Select(p => new PawnResult { pawn = p }).ToList();
                var sel = Verse.Find.Selector.SingleSelectedThing as Pawn;
                if (sel != null && sel != lastFollowed && rows.Any(r => r.pawn == sel)) chosen = sel;
                if (sel != null) lastFollowed = sel;
            }
            else rows = CandidateUtil.Ranked(selected, geneHash);
            if (rows.Count == 0) { pawn = null; current = null; return; }
            var found = rows.FirstOrDefault(r => r.pawn == chosen);
            if (found == null) { found = rows[0]; chosen = found.pawn; }
            pawn = found.pawn;
            current = found;
        }

        string Label(PawnResult r) => Overview
            ? r.pawn.LabelShort + " (" + r.pawn.ageTracker.AgeBiologicalYears + ")"
            : "XP_CandLabel".Translate(r.pawn.LabelShort, r.pawn.ageTracker.AgeBiologicalYears, r.passionsLost).ToString() + XenoSuffix(r.pawn);

        // 이미 이종 유전자가 있으면 표시 — 이식하면 그 유전자는 전부 사라진다 (2026-12-03 사용자)
        static string XenoSuffix(Pawn p)
        {
            int n = p.genes?.Xenogenes?.Count ?? 0;
            return n > 0 ? " · " + "XP_HasXenogenes".Translate(n).ToString() : "";
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (rows == null || Event.current.type == EventType.Layout)
            {
                Rebuild();
                float h = WantedHeight, w = WantedWidth;
                if (Mathf.Abs(windowRect.height - h) > 0.5f || Mathf.Abs(windowRect.width - w) > 0.5f)
                {
                    windowRect.height = h;
                    windowRect.width = w;
                    if (windowRect.yMax > UI.screenHeight) windowRect.y = Mathf.Max(0f, UI.screenHeight - h);
                }
            }
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;

            if (pawn == null)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(inRect.x, inRect.y + HeaderH, inRect.width, 40f), "XP_NoCandidates".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                return;
            }

            // 선택 줄
            int idx = rows.FindIndex(r => r.pawn == pawn);
            float pw = inRect.width - 24f;
            var prevR = new Rect(inRect.x, inRect.y, 30f, 30f);
            bool showBadge = !Overview && current != null && current.passionsLost > 0;
            float badgeW = showBadge ? 110f : 0f;
            var labR = new Rect(inRect.x + 34f, inRect.y, pw - 68f - badgeW, 30f);
            if (showBadge)
            {
                Text.Anchor = TextAnchor.MiddleRight;
                Widgets.Label(new Rect(labR.xMax + 2f, inRect.y, badgeW - 4f, 30f),
                    "XP_PassionsLostN".Translate(current.passionsLost).ToString().Colorize(ColorLibrary.RedReadable));
                Text.Anchor = TextAnchor.UpperLeft;
            }
            var nextR = new Rect(inRect.x + pw - 30f, inRect.y, 30f, 30f);
            if (Widgets.ButtonText(prevR, "<") && rows.Count > 0) chosen = rows[(idx - 1 + rows.Count) % rows.Count].pawn;
            if (Widgets.ButtonText(nextR, ">") && rows.Count > 0) chosen = rows[(idx + 1) % rows.Count].pawn;
            if (Widgets.ButtonText(labR, Label(rows[Mathf.Max(0, idx)]).Truncate(labR.width - 16f)))
            {
                var opts = rows.Select(r =>
                {
                    var rr = r;
                    return new FloatMenuOption(Label(rr), () => { chosen = rr.pawn; });
                }).ToList();
                Find.WindowStack.Add(new FloatMenu(opts));
            }

            // 바닐라 캐릭터 카드
            Vector2 cs = CharacterCardUtility.PawnCardSize(pawn);
            var cardR = new Rect(inRect.x, inRect.y + HeaderH + 2f, cs.x, cs.y);
            CardPreview.pawn = pawn;
            CardPreview.result = (!Overview && selected.Count > 0) ? current : null;
            CardPreview.genes = CardPreview.result != null ? selected : null;
            try { CharacterCardUtility.DrawCharacterCard(cardR, pawn); }
            catch (Exception e)
            {
                if (!errLogged) { errLogged = true; Log.Warning("[ColonistSkillCompare] DrawCharacterCard failed: " + e); }
            }
            finally { CardPreview.pawn = null; CardPreview.result = null; CardPreview.genes = null; }
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
        }
    }
}
