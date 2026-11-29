using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SteveBenchmark;

internal static class GraderAudit
{
    internal static void CheckLogger()
    {
        string[] states=["ready","logging","missing"];
        string[] events=["tap","sample","card_out","card_in"];
        string[] actions=["none","open","append","close","gap"];
        var rules=(from state in states from ev in events select new[]{state,ev,state,"none"}).ToArray();
        void Set(string state,string ev,string next,string action)
        {
            var rule=rules.Single(r=>r[0]==state && r[1]==ev);rule[2]=next;rule[3]=action;
        }
        Set("ready","tap","logging","open");Set("ready","card_out","missing","none");
        Set("logging","sample","logging","append");Set("logging","tap","ready","close");
        Set("logging","card_out","missing","gap");Set("missing","card_in","ready","none");
        var score=typeof(Dashboard).Assembly.GetType("SteveBenchmark.Cases")!.GetMethod("GradeLogger",BindingFlags.Static|BindingFlags.NonPublic)!;
        bool Passed(bool exhaustive)
        {
            // Reverse the rule order and explicitly declare all no-ops, another legal implementation.
            var submission=JsonSerializer.SerializeToNode(new{rules=rules.Reverse()})!.AsObject();
            object grade=score.Invoke(null,[new JsonObject?[]{submission},exhaustive])!;
            return (double)grade.GetType().GetProperty("Percent")!.GetValue(grade)! == 100;
        }
        if(!Passed(false)||!Passed(true))throw new InvalidOperationException("Rejected a valid alternative logger.");
        int tested=0,legacyAccepted=0,currentAccepted=0;
        foreach(var row in rules)
        {
            string next=row[2], action=row[3];
            foreach(string destination in states)
            foreach(string output in actions)
            {
                if(destination==next && output==action)continue;
                row[2]=destination;row[3]=output;tested++;
                if(Passed(false))legacyAccepted++;
                if(Passed(true))currentAccepted++;
            }
            row[2]=next;row[3]=action;
        }
        if(tested!=168 || legacyAccepted!=1 || currentAccepted!=0)
            throw new InvalidOperationException($"Logger mutation audit: {tested} tested, {legacyAccepted} legacy and {currentAccepted} current full passes.");
        Console.WriteLine("Logger mutation audit: legacy accepted 1 of 168 wrong single-transition variants, current accepted 0. An equivalent implementation passed both.");
    }
}
