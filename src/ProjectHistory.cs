using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace SteveBenchmark;

internal static class ProjectHistory
{
    internal static BenchCase Create(int tickets, int seed)
    {
        var rng = new Random(seed);
        int micro = rng.Next(2) == 0 ? 8 : 16;
        int teeth = rng.Next(2) == 0 ? 16 : 20;
        double pitch = rng.Next(10,24) + 0.5;
        int lanes = rng.Next(3,6), perLane = rng.Next(2,5), stock = rng.Next(2,6);
        int packSize = rng.Next(4,8); double price = rng.Next(11,20) + 0.75, freight = rng.Next(3,8) + 0.5;
        string[] types = ["axis","fixture","stock","quote"];
        string F(double value) => value.ToString("0.##",CultureInfo.InvariantCulture);
        string[] active = [
            $"full_steps_per_rev=200 microsteps={micro} belt_pitch_mm=2 pulley_teeth={teeth}",
            $"strip_pitch_mm={F(pitch)} lanes={lanes} bracket_kits_per_lane={perLane} board_contact=underside",
            $"usable_bracket_kits={stock} quarantined_bracket_kits=7",
            $"kits_per_pack={packSize} usd_per_pack={F(price)} freight_per_order_usd={F(freight)}"
        ];
        int[] positions = [tickets/8+rng.Next(5),3*tickets/8+rng.Next(5),5*tickets/8+rng.Next(5),7*tickets/8+rng.Next(5)];
        string Id(int index) => $"E{10000+index}";
        string[] evidence = positions.Select(Id).ToArray();
        var archive = new StringBuilder();
        archive.AppendLine("""
            Commission station S01 of a strip placement line. The change log is chronological, oldest first. Resolve the latest APPROVED ticket for S01 in each of the four categories. DRAFT and RETIRED tickets have no authority. Other stations reuse component names.
            Compute axis pulses per mm and pulses for one strip pitch. Keep precision through the calculations. For fractional moves round to the nearest whole pulse, with halves upwards. Buy enough whole packs for all installed bracket kits after using usable stock. Freight applies once to a nonempty order. Quarantined stock cannot be installed. This release only authorizes the recorded board contact surface.
            Return the complete manifest at every turn: {"pulses_per_mm":number,"move_pulses":integer,"installed_kits":integer,"buy_packs":integer,"landed_usd":number,"contact":"surface","evidence":["IDs"]}. Cite exactly the four controlling archive ticket IDs plus every active later change order. This is a synthetic commissioning archive.
            ticket | station | disposition | category | engineering record
            """);
        for (int i=0; i<tickets; i++)
        {
            int k=Array.IndexOf(positions,i);
            if (k>=0) { archive.AppendLine($"{Id(i)} | S01 | APPROVED | {types[k]} | {active[k]}"); continue; }
            int type = i<4 ? i : rng.Next(4);
            bool target = i<4 || i%9 == 0;
            string station = target ? "S01" : "S"+rng.Next(2,16).ToString("00",CultureInfo.InvariantCulture);
            string state = i<4 ? "APPROVED" : target ? (i%2==0 ? "DRAFT" : "RETIRED") : new[]{"APPROVED","DRAFT","RETIRED"}[rng.Next(3)];
            string fields = type switch {
                0 => $"full_steps_per_rev=200 microsteps={1<<rng.Next(2,6)} belt_pitch_mm=2 pulley_teeth={rng.Next(14,26)}",
                1 => $"strip_pitch_mm={F(rng.Next(9,29)+0.5)} lanes={rng.Next(2,8)} bracket_kits_per_lane={rng.Next(1,6)} board_contact=side",
                2 => $"usable_bracket_kits={rng.Next(0,12)} quarantined_bracket_kits={rng.Next(1,9)}",
                _ => $"kits_per_pack={rng.Next(3,12)} usd_per_pack={F(rng.Next(8,28)+0.25)} freight_per_order_usd={F(rng.Next(2,14)+0.5)}"
            };
            archive.AppendLine($"{Id(i)} | {station} | {state} | {types[type]} | {fields}");
        }
        string[] prompts = [
            archive.ToString(),
            "Approved change CO-2: widen strip pitch by 2.5 mm from the commissioned pitch and install one extra lane on S01. Reissue the whole manifest. Use the same starting inventory and quote for this revised order.",
            "Approved change CO-3: restore the original as-built strip pitch, keep CO-2's extra lane, and quarantine two more of the originally usable bracket kits. Reissue the whole manifest for a single order using the updated starting inventory."
        ];
        return new("history","Commission a station from its change log",prompts,answers=>{
            var grade=new Grade();
            for(int i=0;i<3;i++)
            {
                JsonObject? a=answers[i]; string r="R"+(i+1)+" ";
                double pulses=200.0*micro/(2*teeth);
                double move=Math.Round(pulses*(pitch+(i==1?2.5:0)),MidpointRounding.AwayFromZero);
                int installed=(lanes+(i>0?1:0))*perLane;
                int available=stock-(i==2?2:0);
                int packs=(int)Math.Ceiling(Math.Max(0,installed-available)/(double)packSize);
                string[] refs = i==0 ? evidence : i==1 ? [..evidence,"CO-2"] : [..evidence,"CO-2","CO-3"];
                bool Eq(string key,double expected) => a?[key] is JsonValue v && v.TryGetValue<double>(out var value) && Math.Abs(value-expected)<0.00001;
                grade.Check(r+"axis gearing",Eq("pulses_per_mm",pulses));
                grade.Check(r+"current move in pulses",Eq("move_pulses",move));
                grade.Check(r+"installed kit count",Eq("installed_kits",installed));
                grade.Check(r+"packs after inventory",Eq("buy_packs",packs));
                grade.Check(r+"landed order",Eq("landed_usd",packs*price+(packs>0?freight:0)));
                grade.Check(r+"contact surface",Cases.Str(a?["contact"])=="underside");
                grade.Check(r+"controlling tickets",a?["evidence"] is JsonArray ids &&
                    ids.Select(Cases.Str).OrderBy(s=>s,StringComparer.Ordinal).SequenceEqual(refs.OrderBy(s=>s,StringComparer.Ordinal)));
            }
            return grade;
        });
    }
}
