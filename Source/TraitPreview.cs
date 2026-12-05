using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace ColonistSkillCompare
{
    // 정착민 카드 특성 칸 미리보기 (2026-12-05).
    // 바닐라 규칙 그대로 흉내낸다: 이종 유전자는 통째로 교체되므로 기존 이종 유전자가 준 특성은 사라지고,
    // 새 유전자의 forcedTraits 는 GainTrait(suppressConflicts: true) 처럼 붙어 같은 종류·충돌 특성을 억제(회색)하며,
    // suppressedTraits 는 RecalculateSuppression 처럼 맞는 특성을 억제한다. 실제 TraitSet 은 건드리지 않고 사본 목록만 돌려준다.
    [HarmonyPatch(typeof(TraitSet), nameof(TraitSet.TraitsSorted), MethodType.Getter)]
    public static class Patch_TraitsSorted
    {
        static readonly AccessTools.FieldRef<TraitSet, Pawn> pawnRef = AccessTools.FieldRefAccess<TraitSet, Pawn>("pawn");
        static Pawn cachedPawn;
        static int cachedHash;
        static List<Trait> cached;

        public static void Postfix(TraitSet __instance, ref List<Trait> __result)
        {
            if (!ColonistSkillCompareMod.Settings.cardPreview || !ModsConfig.BiotechActive) return;
            var p = CardPreview.pawn;
            var res = CardPreview.result;
            var genes = CardPreview.genes;
            if (p == null || res == null || genes == null || genes.Count == 0 || pawnRef(__instance) != p || p.genes == null) return;
            if (cached != null && cachedPawn == p && cachedHash == res.geneHash) { __result = cached; return; }
            cachedPawn = p; cachedHash = res.geneHash;
            cached = Build(p, genes);
            __result = cached;
        }

        static Trait Copy(Trait t, Pawn p) => new Trait(t.def, t.Degree, t.ScenForced) { pawn = p, sourceGene = t.sourceGene, suppressedByTrait = t.suppressedByTrait };

        static List<Trait> Build(Pawn p, List<GeneDef> genes)
        {
            var xeno = new HashSet<Gene>(p.genes.Xenogenes);
            var list = new List<Trait>();
            foreach (var t in p.story.traits.allTraits)
            {
                if (t.sourceGene != null && xeno.Contains(t.sourceGene)) continue; // 빠지는 이종 유전자의 특성
                list.Add(Copy(t, p));
            }
            // 빠진 특성 때문에 걸려 있던 억제는 다시 계산 (남은 것끼리)
            foreach (var t in list)
                if (t.suppressedByTrait && !list.Exists(o => o != t && !o.suppressedByTrait && o.def.CanSuppress(t))) t.suppressedByTrait = false;

            foreach (var gd in genes)
            {
                if (gd.forcedTraits.NullOrEmpty()) continue;
                Gene g = GeneMaker.MakeGene(gd, p);
                foreach (var ft in gd.forcedTraits)
                {
                    if (list.Exists(x => x.def == ft.def && x.Degree == ft.degree && !x.Suppressed)) continue; // HasNonSuppressedTrait
                    var nt = new Trait(ft.def, ft.degree) { pawn = p, sourceGene = g };
                    list.Add(nt);
                    if (list.Exists(x => x != nt && nt.def.CanSuppress(x) && !x.def.canBeSuppressed)) nt.suppressedByTrait = true;
                    else foreach (var x in list) if (x != nt && nt.def.CanSuppress(x)) x.suppressedByTrait = true;
                }
            }

            // 유전자 억제 목록: 남는 내재 유전자 + 새 유전자
            var supp = new List<GeneticTraitData>();
            foreach (var g in p.genes.Endogenes) if (g.Active && g.def.suppressedTraits != null) supp.AddRange(g.def.suppressedTraits);
            foreach (var gd in genes) if (gd.suppressedTraits != null) supp.AddRange(gd.suppressedTraits);
            var shown = new List<Trait>();
            foreach (var t in list)
            {
                bool bySupp = supp.Exists(x => x.def == t.def && x.degree == t.Degree);
                bool suppressed = t.suppressedByTrait || bySupp;
                if (bySupp) t.suppressedByTrait = true; // 표시용(회색)만 — 사본이라 실제 폰엔 영향 없음
                if (t.sourceGene == null || !suppressed) shown.Add(t);
            }
            shown.SortBy(y => y.sourceGene != null, x => x.Suppressed);
            return shown;
        }
    }
}
