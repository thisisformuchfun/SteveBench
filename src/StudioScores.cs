namespace SteveBenchmark;

internal static class StudioScores
{
    internal static void Write(string folder,Plan plan,IReadOnlyList<SummaryRow> rows,string promptHash)
    {
        var pack=plan.Studio!;
        var families=pack.Jobs.GroupBy(x=>x.Family).ToArray();
        var anchor=rows[0];
        var paired=rows.Skip(1).Select(row=>new{model=row.Model,against=anchor.Model,families=families.Select(f=>{
            var common=f.Where(j=>row.StudioOutcomes!.ContainsKey(j.Id)&&anchor.StudioOutcomes!.ContainsKey(j.Id)).ToArray();
            int wins=common.Count(j=>row.StudioOutcomes![j.Id]&&!anchor.StudioOutcomes![j.Id]);
            int losses=common.Count(j=>!row.StudioOutcomes![j.Id]&&anchor.StudioOutcomes![j.Id]);
            return new{family=f.Key,wins,losses,ties=common.Length-wins-losses,paired=common.Length,unpaired=f.Count()-common.Length};
        })});
        var coverage=families.Select(f=>{
            var ids=f.Select(j=>j.Id).ToArray();
            bool complete=rows.All(r=>ids.All(id=>r.StudioOutcomes!.ContainsKey(id)));
            bool allSolved=complete&&rows.All(r=>ids.All(id=>r.StudioOutcomes![id]));
            int distinctPackets=f.Select(job=>job.PublicWorkHash).Distinct(StringComparer.Ordinal).Count();
            return new{family=f.Key,orders=ids.Length,distinctPackets,allModelsGraded=complete,allModelsSolved=allSolved,
                reviewForHarderOrders=rows.Count>=2&&distinctPackets>=3&&allSolved};
        });
        Data.Save(Path.Combine(folder,"studio-report.json"),new{pack.Version,pack.Source,pack.Hash,promptHash,seed=plan.Config.VariantSeed,
            maxTokens=plan.Config.MaxTokens,timeoutSeconds=plan.Config.TimeoutSeconds,models=rows.Select(r=>new{r.Model,r.StudioSolved,r.StudioDone,r.StudioTotal,r.StudioFamilies}),
            pairedAgainstFirst=paired,coverage});
    }
}
