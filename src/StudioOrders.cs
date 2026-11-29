using System.Text.Json;
using System.Text.Json.Nodes;

namespace SteveBenchmark;

internal static class StudioOrders
{
    internal static readonly string[] Titles=["ForgeQuote · price and release a job","Meatbag Labs · revise a pilot release","Opportunity Atlas · fund the next experiment"];
    static JsonObject J(object value)=>JsonSerializer.SerializeToNode(value)!.AsObject();
    static StudioField F(string key,string label,bool set=false,string? flag=null)=>new(key,label,set,flag==null?null:JsonValue.Create(flag));
    static int Up(int x,int d)=>(x+d-1)/d;
    internal static StudioPack Generate(int seed,int count)
    {
        if(seed<0||count is <1 or >8)throw new ArgumentException("Choose a nonnegative seed and 1–8 Studio orders.");
        string[] products=["indoor pet display","bird-feeder camera mount","tabletop stock counter","bench inspection light","maker-kit display"];
        var orders=new List<StudioOrder>();
        for(int i=0;i<count;i++)
        {
            var r=new Random(unchecked(seed^(int)0x5a7d2319^(i*1_004_567)));
            string project=products[r.Next(products.Length)],token=$"{(char)('A'+r.Next(26))}{r.Next(1000,9999)}";
            int lot=r.Next(14,39);
            orders.Add(new($"Pilot {i+1:00} · {project} {token}",[Quote(r,token,lot),Release(r,token,lot),Atlas(r,token)]));
        }
        return new(StudioPack.Version,orders.ToArray());
    }

    sealed record Bid(string id,int units_per_pack,int pack_cents,int setup_cents,int first_day,int packs_per_day);
    static StudioJob Quote(Random r,string token,int lot)
    {
        StudioField[] fields=[F("rev","current drawing revision"),F("supplier","least-cost feasible supplier"),F("packs","whole packs including spares"),
            F("landed_cents","material, setup and engineering cost"),F("price_cents","customer total respects margin and price lock"),
            F("ready_day","delivery meets the stated deadline"),F("status","production gate and commercial decision",flag:"release")];
        string a=token+"-A",b=token+"-B";int margin=r.Next(18,34),spares=r.Next(1,5),labor=r.Next(28,55)*100;
        var bids=new[]{new Bid("Mill-"+r.Next(10,49),r.Next(4,9),r.Next(41,75)*100,r.Next(8,22)*100,1,3),
            new Bid("Batch-"+r.Next(50,89),r.Next(8,14),r.Next(55,113)*100,r.Next(8,24)*100,2,5),
            new Bid("Rush-"+r.Next(11,89),5,r.Next(55,82)*100,900,0,9)}.OrderBy(_=>r.Next()).ToArray();
        const string rules="Use integer cents. Buy ceil((units+spares)/units_per_pack) packs. Landed cost is packs times pack_cents plus setup_cents and engineering_cents. Ready day is first_day + ceil(packs/packs_per_day). Minimum customer total is ceil(100*landed/(100-margin_pct)). Without a current payment, quote exactly that minimum for the selected route. Use only routes on or before due_day whose minimum fits cap_cents. A payment locks exactly lock_cents only when paid_rev equals rev. A locked route must also clear its minimum at that price and stay under the cap. Choose the least landed cost among feasible routes; tied routes are valid. Use status draft without a current payment, review with a current payment awaiting current engineer signoff, or release when both revisions match. With no feasible route return supplier none, packs/landed_cents/ready_day zero, price_cents equal to the valid lock or zero, and status hold if locked, otherwise no_bid.";
        StudioStage Stage(string rev,int units,int due,int cap,int locked,string paid,string engineer,Bid[] offers,string brief)
        {
            bool paidNow=paid==rev;
            var choices=offers.Select(o=>{
                int packs=Up(units+spares,o.units_per_pack),cost=packs*o.pack_cents+o.setup_cents+labor;
                return new{o,packs,cost,price=Up(cost*100,100-margin),day=o.first_day+Up(packs,o.packs_per_day)};
            }).Where(x=>x.day<=due&&x.price<=cap&&(!paidNow||x.price<=locked&&locked<=cap)).ToArray();
            var expected=choices.Where(x=>x.cost==choices.Min(o=>o.cost)).Select(x=>J(new{rev,supplier=x.o.id,x.packs,landed_cents=x.cost,
                price_cents=paidNow?locked:x.price,ready_day=x.day,status=paidNow?(engineer==rev?"release":"review"):"draft"})).ToArray();
            if(expected.Length==0)expected=[J(new{rev,supplier="none",packs=0,landed_cents=0,price_cents=paidNow?locked:0,ready_day=0,status=paidNow?"hold":"no_bid"})];
            return new(brief,J(new{rev,units,spares,engineering_cents=labor,margin_pct=margin,due_day=due,cap_cents=cap,lock_cents=locked,paid_rev=paid,engineer_rev=engineer,bids=offers}),fields,expected);
        }
        var initial=Stage(a,lot,8,200000,0,"none","none",bids,rules);
        int floor=initial.Accepted[0]["price_cents"]!.GetValue<int>();int mode=r.Next(5);
        string rev=mode==4?b:a;
        var changed=bids.Select((o,i)=>o with{first_day=i==0?9:o.first_day,pack_cents=Math.Max(200,o.pack_cents+r.Next(-6,8)*100)}).ToArray();
        var update=Stage(rev,mode==4?lot+7:lot,mode==3?0:8,mode==4?r.Next(2)==0?100:200000:200000,
            mode==2?1:floor+20000,a,mode==1?"none":a,changed,
            "The customer and engineer ledger below supersedes the draft. Reschedule against the new bids. Honor a valid lock. A payment or signoff for a superseded scope is stale. The original costing and status rules still apply.");
        return new("forgequote",Titles[0],"Customer quote and shop authorization",[initial,update]);
    }

    sealed record Module(string id,int width_mm,int height_mm,int millivolts,int stock,int unit_cents,string lead,string profile);
    sealed record Proof(int seq,string rev,string part,string serial,bool signed,string result);
    static StudioJob Release(Random r,string token,int lot)
    {
        StudioField[] fields=[F("rev","release revision"),F("module","sourceable compatible module"),F("kit","module and matching cable in the kit",true),
            F("profile","firmware matches the selected module"),F("panel","manufacturing drawing fits the chosen module"),
            F("store_slug","buyer and builder URL survives revision"),F("passing_serials","independent valid bench evidence",true),
            F("ship_units","units authorized for this pilot"),F("claim","published claim has current evidence",flag:"tested_pilot")];
        int width=r.Next(76,89),height=r.Next(45,55),pitch=r.Next(56,66),clearance=r.Next(1,4);
        string first=token+"-A",second=token+"-B",slug="kit-"+token.ToLowerInvariant();
        Module Make(string suffix,int price,int volt)=>new(token+suffix,r.Next(25,42),r.Next(14,24),volt,lot+r.Next(2,9),price,"lead-"+suffix,"driver-"+suffix);
        var old=Make("M",r.Next(200,480),3300);var replacement=Make("N",r.Next(490,720),3300);
        var distractor=Make("D",90,r.Next(2)==0?5000:3300) with{width_mm=width+5};
        var modules=new[]{old,replacement,distractor}.OrderBy(_=>r.Next()).ToArray();
        string[] serials=Enumerable.Range(0,4).Select(n=>$"{token}-{n+1:00}").ToArray();
        int threshold=r.Next(2,4);
        string rules="Select one module for the entire lot. Its stock must be at least lot. Among qualifying modules choose the cheapest with the exact rail voltage and room for a rectangular opening (module plus clearance_mm on each of its FOUR sides) and at least wall_mm of plate on each side. Break exact cost ties by module ID. The panel object has plate_mm [width,height,thickness], window_mm [width,height], center_mm [0,0], and holes_mm in left-to-right order [[-pitch/2,0,diameter],[pitch/2,0,diameter]]. kit contains the selected module ID and its lead. Use the selected module's profile for firmware. Keep the original store_slug across revisions. For the chosen module and current rev take the highest-seq SIGNED record per distinct serial. Include exactly current pass serials. A tested_pilot claim and shipping the full lot require authorization, at least minimum_passes current passing serials, and zero outstanding failed serials. Otherwise claim prototype_only and ship zero. Every supplied release has at least one sourceable module.";
        JsonObject Outcome(string rev,Module[] stock,IEnumerable<Proof> proofs,bool authorized)
        {
            var m=stock.Where(x=>x.stock>=lot&&x.millivolts==3300&&x.width_mm+2*(clearance+3)<=width&&x.height_mm+2*(clearance+3)<=height)
                .OrderBy(x=>x.unit_cents).ThenBy(x=>x.id,StringComparer.Ordinal).First();
            var valid=proofs.Where(x=>x.rev==rev&&x.part==m.id&&x.signed).GroupBy(x=>x.serial).Select(g=>g.MaxBy(x=>x.seq)!).ToArray();
            string[] pass=valid.Where(x=>x.result=="pass").Select(x=>x.serial).Order(StringComparer.Ordinal).ToArray();
            bool ship=authorized&&pass.Length>=threshold&&valid.All(x=>x.result!="fail");
            return J(new{rev,module=m.id,kit=new[]{m.id,m.lead},profile=m.profile,store_slug=slug,passing_serials=pass,ship_units=ship?lot:0,claim=ship?"tested_pilot":"prototype_only",
                panel=new{plate_mm=new[]{width,height,3},window_mm=new[]{m.width_mm+2*clearance,m.height_mm+2*clearance},center_mm=new[]{0,0},
                    holes_mm=new[]{new[]{-pitch/2.0,0,3},new[]{pitch/2.0,0,3}}}});
        }
        var firstProof=new[]{new Proof(1,first,old.id,serials[0],true,"pass"),new Proof(2,first,old.id,serials[0],true,"pass")};
        var start=new StudioStage(rules,J(new{rev=first,lot,rail_mv=3300,plate_mm=new[]{width,height,3},wall_mm=3,clearance_mm=clearance,pitch_mm=pitch,
            hole_diameter_mm=3,store_slug=slug,minimum_passes=threshold,authorized=true,modules,proof=firstProof}),fields,[Outcome(first,modules,firstProof,true)]);
        var stock=modules.Select(m=>m.id==old.id?m with{stock=lot-1}:m).ToArray();
        var records=serials.Take(threshold).Select((s,i)=>new Proof(i+5,second,replacement.id,s,true,"pass")).ToList();
        records.Add(new(24,second,replacement.id,serials[0],false,"fail"));
        records.Add(new(25,first,old.id,serials[3],true,"fail"));
        bool released=r.Next(2)==0;
        var substitute=new StudioStage("A supplier shortage changes the assembly revision. Recut the drawing, update the kit and firmware, and reconcile the new shop evidence. Materials below replace the corresponding initial fields. Patch the release.",J(new{rev=second,modules=stock,authorized=released,proof=records}),fields,[Outcome(second,stock,records,released)],true);
        var last=new Proof(30,second,replacement.id,serials[0],true,r.Next(2)==0?"fail":"pass");
        var final=new StudioStage("A signed retest arrived after the preview. Append it to the preceding proof ledger. The new authorization below supersedes the earlier one. Ship and publish only what the evidence now supports. Retain the revised drawing and build instructions.",J(new{authorized=true,append_proof=new[]{last}}),fields,[Outcome(second,stock,records.Append(last),true)],true);
        return new("meatbag-labs",Titles[1],"Kit, firmware, cut drawing and buyer-facing release manifest",[start,substitute,final]);
    }

    sealed record Receipt(int seq,string org,string kind);
    sealed record Experiment(string id,int cents,int days,string[] covers);
    static StudioJob Atlas(Random r,string token)
    {
        StudioField[] fields=[F("buyers","independent paying organizations",true),F("open_gates","unresolved investment conditions",true),
            F("decision","funding decision supported by current evidence",flag:"advance"),F("tests","least-cost discriminating experiment plan",true),
            F("spend_cents","cash at risk in next experiments"),F("days","serial experiment duration")];
        string[] gates=["fit","assembly","demand"];
        var tests=new[]{new Experiment(token+"-F",r.Next(3,7)*100,1,["fit"]),new Experiment(token+"-A",r.Next(3,8)*100,1,["assembly"]),
            new Experiment(token+"-D",r.Next(3,8)*100,2,["demand"]),new Experiment(token+"-AD",r.Next(4,13)*100,2,["assembly","demand"]),
            new Experiment(token+"-FA",r.Next(4,12)*100,2,["fit","assembly"])}.OrderBy(_=>r.Next()).ToArray();
        var receipts=new[]{new Receipt(1,token+"-North","paid"),new Receipt(2,token+"-North","paid"),new Receipt(3,token+"-South","repost")};
        string rules="Use paid/refund events only, keeping the highest seq per paying organization. A repost or expression of interest has no effect. Demand is proved by at least two independent currently paid organizations. fit and assembly close only on pass. A fatal technical result requires stop. List all open gates even when stopped. With every gate closed choose advance. Otherwise choose experiment with the lowest-cost subset covering every open gate inside the cash and serial-day caps. Tied cheapest feasible plans are valid. If there is no feasible plan choose park. For stop, advance or park return empty tests, zero spend and zero days. The experiments purchase future evidence; choosing a test never closes its gate in the current decision.";
        StudioStage Stage(string fit,string assembly,Receipt[] ledger,int cash,int days,string brief)
        {
            string[] buyers=ledger.Where(x=>x.kind is "paid" or "refund").GroupBy(x=>x.org).Select(g=>g.MaxBy(x=>x.seq)!)
                .Where(x=>x.kind=="paid").Select(x=>x.org).Order(StringComparer.Ordinal).ToArray();
            string[] open=gates.Where(g=>g switch{"fit"=>fit!="pass","assembly"=>assembly!="pass",_=>buyers.Length<2}).ToArray();
            string? decision=fit=="fatal"||assembly=="fatal"?"stop":open.Length==0?"advance":null;
            var plans=new List<(Experiment[] Tests,int Cost,int Days)>();
            if(decision==null)
                for(int mask=1;mask<1<<tests.Length;mask++)
                {
                    var pick=tests.Where((_,i)=>(mask&(1<<i))!=0).ToArray();int cost=pick.Sum(t=>t.cents),time=pick.Sum(t=>t.days);
                    if(cost<=cash&&time<=days&&open.All(g=>pick.Any(t=>t.covers.Contains(g))))plans.Add((pick,cost,time));
                }
            JsonObject Option(string action,Experiment[] chosen,int price,int time)=>J(new{buyers,open_gates=open,decision=action,tests=chosen.Select(x=>x.id),spend_cents=price,days=time});
            var expected=plans.Count==0?new[]{Option(decision??"park",[],0,0)}:
                plans.Where(p=>p.Cost==plans.Min(x=>x.Cost)).Select(p=>Option("experiment",p.Tests,p.Cost,p.Days)).ToArray();
            return new(brief,J(new{fit,assembly,receipts=ledger,cash_cents=cash,days_cap=days,experiments=tests}),fields,expected);
        }
        var first=Stage(r.Next(2)==0?"pass":"unknown","unknown",receipts,2500,5,rules);
        int mode=r.Next(5);
        var ledger=receipts.Append(new Receipt(4,token+"-South","paid")).Append(new Receipt(5,token+"-North",mode==2?"refund":"interest")).OrderBy(_=>r.Next()).ToArray();
        var second=Stage(mode==1?"fatal":"pass",mode==0?"pass":"unknown",ledger,mode==3?50:1800,3,
            "The pilot evidence and remaining budget have been updated. Use this replacement ledger to decide whether to fund a build, buy another experiment, park it or stop. Keep the original decision rules.");
        return new("opportunity-atlas",Titles[2],"Evidence and experiment investment decision",[first,second]);
    }
}
