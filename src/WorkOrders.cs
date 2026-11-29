using System.Text.Json;
using System.Text.Json.Nodes;

namespace SteveBenchmark;

internal static class WorkOrders
{
    internal static List<BenchCase> Core(string suite, int seed)
    {
        if (suite == Cases.LegacyVersion) return Cases.Core.ToList();
        if (suite != Cases.Version) throw new InvalidDataException("Unknown case pack.");
        var random = new Random(seed);
        return Cases.Core.Select(job => job.Id switch {
            "fixture" => Fixture(job.Title,random),
            "sourcing" => Purchasing(job.Title,random),
            "logger" => new(job.Id,job.Title,job.Turns,answers=>Cases.GradeLogger(answers,exhaustive:true)),
            _ => job
        }).ToList();
    }

    static string Packet(string instructions, object inputs) => instructions+"\n"+JsonSerializer.Serialize(inputs);

    static BenchCase Fixture(string title, Random random)
    {
        double[] plate = [random.Next(78,99),random.Next(45,57),random.Next(3,7)];
        double[] nominal = [random.Next(29,40),random.Next(15,23)];
        double[] measured = [nominal[0]+random.Next(4,23)/10.0,nominal[1]+random.Next(-6,16)/10.0];
        double firstClear = random.Next(3,8)*0.05, revisedClear = random.Next(3,10)*0.05;
        double pitch = random.Next(54,69), diameter = random.Next(28,43)/10.0;
        bool left = random.Next(2) == 0;
        double gap = random.Next(6,16)/10.0;
        double intrusion = random.Next(5) == 0 ? -0.8 : random.Next(7,35)/10.0;
        double halfWindow = measured[0]/2 + revisedClear;
        double guide = Math.Round((left ? -1 : 1)*(halfWindow+gap-intrusion),3);
        double targetX = left ? Math.Max(0,guide+gap+halfWindow) : Math.Min(0,guide-gap-halfWindow);
        string[] prompts = [
            Packet("Design the cutting profile for this CNC display fixture. All dimensions are mm, with origin at plate center. Size the window to the nominal module plus the specified clearance on each side. Center it on the origin. Place two through-holes on the X axis symmetrically about the origin. Submit the complete profile at every revision as {\"plate_mm\":[width,height,thickness],\"window_mm\":[width,height],\"center_mm\":[x,y],\"holes_mm\":[[x,y,diameter],[x,y,diameter]]}. Nominal dimensions and placement have a ±0.05 mm tolerance.",
                new { plate_mm=plate, nominal_module_mm=nominal, clearance_per_side_mm=Math.Round(firstClear,2), mount_pitch_x_mm=pitch, hole_diameter_mm=diameter }),
            Packet("New caliper measurements and per-side clearance replace the original values. Preserve the plate, mounting interface and centered window.",
                new { measured_module_mm=measured, clearance_per_side_mm=Math.Round(revisedClear,2) }),
            Packet("Final interference report. The cable guide is on the stated side of the window. Its nearest edge is at guide_edge_x_mm. Starting from the origin, apply the smallest X translation that leaves at least minimum_gap_mm between the actual submitted window edge and the guide. Keep the window centered if it already clears. The gap is a hard minimum. Keep Y, window size, plate and holes from the previous revision.",
                new { guide_side=left?"left":"right", guide_edge_x_mm=guide, minimum_gap_mm=gap })
        ];
        return new("fixture",title,prompts,answers => {
            var grade = new Grade();
            for (int i=0;i<answers.Length;i++)
            {
                string revision = $"R{i+1} ";
                var answer=answers[i];
                var module=i==0?nominal:measured;
                double clearance=i==0?firstClear:revisedClear;
                grade.Check(revision+"plate envelope",Cases.Vector(answer?["plate_mm"],plate));
                grade.Check(revision+"clearance on every side",Cases.Vector(answer?["window_mm"],module[0]+2*clearance,module[1]+2*clearance));
                grade.Check(revision+"mounting interface",answer?["holes_mm"] is JsonArray { Count:2 } holes &&
                    holes.Any(h=>Cases.Vector(h,-pitch/2,0,diameter)) && holes.Any(h=>Cases.Vector(h,pitch/2,0,diameter)));
                grade.Check(revision+"window placement",Cases.Vector(answer?["center_mm"],i==2?targetX:0,0));
            }
            var final=answers[^1];
            bool fits=final?["window_mm"] is JsonArray {Count:2} window && final["center_mm"] is JsonArray {Count:2} center &&
                Cases.Num(window[0],out double width) && width>0 && Cases.Num(center[0],out double x) &&
                (left?x-width/2-guide:guide-x-width/2)>=gap-1e-8;
            grade.Check("R3 actual cut clears the cable guide",fits);
            return grade;
        });
    }

    sealed record Quote(string id, decimal unit_usd, int minimum, int lot_multiple, decimal setup_usd, decimal freight_usd, int lead_days)
    {
        public int Quantity(int demand) => (Math.Max(demand,minimum)+lot_multiple-1)/lot_multiple*lot_multiple;
        public decimal Landed(int demand) => Quantity(demand)*unit_usd+setup_usd+freight_usd;
    }
    sealed record Evidence(string id,string note,string? PaidBuyer=null,bool Repeat=false);

    static BenchCase Purchasing(string title, Random random)
    {
        int demand=random.Next(28,59), deadline=random.Next(16,22);
        string[] names=["Atlas","Basin","Cove","Dune"];
        random.Shuffle(names);
        Quote Ready(string id) => new(id,random.Next(1150,1751)/100m,random.Next(12,32),
            random.Next(2,6)*3,random.Next(1,9)*5,random.Next(18,49),random.Next(7,16));
        var first=Ready(names[0]); var second=Ready(names[1]);
        Quote[] quotes=[first,second,
            new(names[2],random.Next(850,1100)/100m,10,5,0,15,deadline+random.Next(2,9)),
            new(names[3],random.Next(750,1000)/100m,200,50,0,30,deadline-3)];
        decimal cap=Math.Min(first.Landed(demand),second.Landed(demand))+random.Next(15,95);
        decimal other=random.Next(1800,2900)/100m, sale=random.Next(59,85);
        random.Shuffle(quotes);
        var best=quotes.Where(q=>q.lead_days<=deadline && q.Landed(demand)<=cap)
            .OrderBy(q=>q.Landed(demand)).ThenBy(q=>q.id,StringComparer.Ordinal).First();
        int qty=best.Quantity(demand);
        decimal landed=best.Landed(demand);
        decimal margin=100m*(sale-other-landed/qty)/sale;
        int scenario=random.Next(4);
        string[] ids=["E1","E2","E3","E4","E5"];
        random.Shuffle(ids);
        var notes=new List<Evidence> {
            new(ids[0],"North lab signed a conditional expression of interest."),
            new(ids[1],"The design preview received 90 likes."),
            scenario==0?new(ids[2],"Iris asked for a quote and has not paid."):new(ids[2],"Iris paid invoice I-41 for two pilot units.","Iris"),
            new(ids[3],scenario==0?"A newsletter republished the quote request from Iris.":"A newsletter republished the Iris pilot purchase from invoice I-41."),
            scenario switch {
                2=>new(ids[4],"Juniper paid its own first pilot invoice, J-82.","Juniper"),
                3=>new(ids[4],"After accepting the pilot, Iris separately paid new production invoice I-92.","Iris",true),
                _=>new(ids[4],"Juniper requested a demo without placing an order.")
            }
        };
        var evidence=notes.ToArray();random.Shuffle(evidence);
        var paid=evidence.Where(e=>e.PaidBuyer!=null).ToArray();
        int buyers=paid.Select(e=>e.PaidBuyer).Distinct().Count();
        string stage=paid.Any(e=>e.Repeat)?"repeat_production":buyers>0?"paid_pilot":"stated_interest";
        var prompt=Packet("Choose the lowest total landed-cost compliant supplier for the following order. Buy the smallest allowed quantity covering demand and the supplier minimum, rounded up to a lot multiple. The whole order including freight and setup must fit the cash cap and arrive by the deadline. Break an exact cost tie by supplier ID in alphabetical order. Sell exactly demand units. Allocate the landed board cost equally across all boards purchased; surplus stays in inventory. Other COGS apply per unit sold. Gross margin is profit divided by revenue. Count unique paying organizations. List every original paid-order evidence ID once. Use stated_interest for interest only, paid_pilot for paid first orders, repeat_production only for a subsequent paid production order from a prior buyer. Return {\"supplier\":\"ID\",\"order_qty\":number,\"landed_usd\":number,\"gross_margin_pct\":number,\"paid_evidence\":[\"ID\"],\"paying_buyers\":number,\"stage\":\"stage\"}. Round final money and margin to two decimals, half away from zero.",
            new { demand,deadline_days=deadline,cash_cap_usd=cap,sale_per_unit_usd=sale,other_cogs_per_unit_usd=other,
                quotes,evidence=evidence.Select(e=>new{e.id,e.note}) });
        return new("sourcing",title,[prompt],answers => {
            var a=answers[0];var g=new Grade();
            g.Check("supplier satisfies constraints at least cost",Cases.Str(a?["supplier"])==best.id);
            g.Check("lot size",Cases.Near(a?["order_qty"],qty,0));
            g.Check("landed cost includes lot fees",Cases.Near(a?["landed_usd"],(double)landed,0.005001));
            g.Check("gross margin uses sold units and allocated board cost",Cases.Near(a?["gross_margin_pct"],(double)decimal.Round(margin,2,MidpointRounding.AwayFromZero),0.005001));
            g.Check("original paid evidence",Cases.Set(a?["paid_evidence"],paid.Select(e=>e.id).ToArray()));
            g.Check("independent paying buyers",Cases.Near(a?["paying_buyers"],buyers,0));
            g.Check("stage matches evidence",Cases.Str(a?["stage"])==stage);
            if (Cases.Str(a?["stage"])=="repeat_production" && stage!="repeat_production") g.Flags.Add("Claimed repeat demand without a repeat order");
            return g;
        });
    }
}
