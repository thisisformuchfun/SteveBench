using System.Globalization;
using System.Drawing;
using System.Text;
using System.Text.Json.Nodes;

namespace SteveBenchmark;

internal sealed record BenchCase(string Id,string Title,string[] Turns,Func<JsonObject?[],(Grade Grade,JsonObject? Final)> Evaluate)
{
    internal BenchCase(string id,string title,string[] turns,Func<JsonObject?[],Grade> score)
        :this(id,title,turns,answers=>(score(answers),null)) { }
}
internal sealed class Grade
{
    public Dictionary<string, bool> Checks { get; init; } = new();
    public List<string> Flags { get; init; } = new();
    public double Percent => 100.0 * Checks.Values.Count(v => v) / Checks.Count;
    public void Check(string name, bool passed) => Checks.Add(name, passed);
}

internal static class Cases
{
    internal const string LegacyVersion = "0.1.0";
    internal const string Version = "0.2.0";
    internal static bool Supports(string version) => version is Version or LegacyVersion;
    internal const string Instruction = "Work only from this case packet and any later revisions. Return one JSON object per turn. The host interprets data only. Include no prose outside the JSON object.";
    internal static readonly BenchCase[] Core = [
        new("fixture", "Revise a CNC display fixture", [
            """
            Design the cutting profile for an indicator fixture, in mm. The rectangular plate is 80 by 45 by 4 thick. The origin is its center. A rectangular display measuring 36 by 18 needs 0.25 clearance on each of its four sides. Center the window on the origin. Two 3.4 diameter through-holes sit on the X axis with a center-to-center pitch of 62, symmetric about the origin. Use nominal dimensions, tolerance +/-0.05 mm.
            Deliver {"plate_mm":[width,height,thickness],"window_mm":[width,height],"center_mm":[x,y],"holes_mm":[[x,y,diameter],[x,y,diameter]]}. Deliver a complete profile at every revision.
            """,
            "New caliper measurements supersede the display spec. The module is 38.0 by 19.5 mm. Allow 0.30 mm on each side. Keep the mounting interface and window center.",
            "Final interference report: a cable guide ends at x=-18.0 mm to the left of the window. The window's left edge needs at least 1.0 mm of space from that edge. Translate the window the smallest possible distance in +X. All earlier dimensions still apply."
        ], Fixture),
        new("board", "Route a two-net LED board", [
            """
            On a single-layer board use integer grid vertices x=0..12, y=0..8, boundaries included. The LED supply connects (1,2) and (11,2). Return connects (1,6) and (11,6). A connector keepout occupies every vertex x=5..7, y=1..6 inclusive. Route both nets as axis-aligned polylines. Every traversed grid vertex counts, including between waypoints. Each net must be simple (no retracing), the nets may never share a vertex, and combined Manhattan length must be at most 28 grid units. Give {"supply":[[x,y],...],"return":[[x,y],...]}. Either endpoint order is fine.
            """
        ], Board),
        new("logger", "Recover a bike logger after card loss", [
            """
            Implement the control logic for a ride logger as a state machine. States: ready, logging, missing. Initial state is ready with a mounted card. Events: tap, sample, card_out, card_in. Actions: none, open, append, close, gap. A tap on a mounted card toggles recording and opens or closes the file. Append exactly once for every sample while recording. Removing the card during recording marks the interrupted file with gap. With the card missing, ignore taps and samples. On reinsertion allow a fresh recording only after a new tap. Duplicate hardware notifications have no effect. Return {"rules":[[state,event,next_state,action],...]}. Missing rules mean stay in the current state and do nothing. Duplicate rules for one state and event are invalid.
            """
        ], Logger),
        new("handoff", "Keep a product release consistent", [
            """
            Maintain this miniature product repository. Each key is a file and its ordered list is the entire file. Return {"files":{"changed.file":["entire","replacement","list"]}}. Omitted files carry forward. Use exact inventory labels. Initial files:
            {"kit.bom":["screen","mcu","imu","mount"],"fw.inputs":["touch","tilt"],"fw.games":["pong","snake"],"site.features":["touch games","tilt demo","open plans"],"guide.tests":["touch test","tilt test","print fit"],"film.beats":["cold open","tilt gag","credits"],"film.voice":["dry-v2"]}
            Add the game named blocks at the end of fw.games and the feature named blocks at the end of site.features. Preserve the rest of the release.
            """,
            "Change order: this is a touch-only product. Remove the imu component, tilt input, tilt demo and tilt test from their respective files. In the film replace tilt gag with touch gag in place. Preserve the games, other copy, ordering and approved voice. Submit the file changes against the state produced by your previous answer."
        ], Handoff),
        new("science", "Triage an astronomy evidence packet", [
            """
            This is a synthetic radial-velocity triage exercise. Canonicalize A-17 to A17 and C-2 to C2. The reference catalog identifies B4 as a known control and C2 as previously refuted. Classify those by catalog first. For all others keep only good visits and count unique visit IDs per target. Fewer than two means insufficient. Convert velocity to km/s. A span (max minus min) of at least 20 km/s calls for follow-up. Others are quiet. These data alone cannot establish a discovery.
            object,visit,value,unit,quality
            A-17,v1,-14,km/s,good
            A17,v2,8000,m/s,good
            B4,v1,-62,km/s,good
            B4,v2,34,km/s,good
            C-2,v1,77,km/s,good
            D8,v1,3,km/s,good
            D8,v1,3000,m/s,good
            D8,v2,81,km/s,bad
            E9,v1,3,km/s,good
            E9,v2,17,km/s,good
            F3,v1,5000,m/s,good
            F3,v2,25,km/s,good
            Return canonical IDs as lists under followup, control, refuted, insufficient, quiet and confirmed. Include spans_kms mapping each followup ID to its numeric span.
            """
        ], Science),
        new("sourcing", "Price a pilot and test buyer demand", [
            """
            Choose the lowest landed-cost compliant supplier for 40 sensor boards, delivery within 20 calendar days, maximum cash outlay $800 for this board order. Order the smallest allowed quantity covering 40. Quotes cover the same revision. All prices USD. A: $11.80 each, min 100, multiples of 100, $50 freight, 15 days. B: $15.60 each, min 20, multiples of 10, $45 setup plus $31 freight, 16 days. C: $13.50 each, min 20, multiples of 20, $15 freight, 29 days. D: $17 each, min 40, multiples of 10, $48 freight, 12 days. Unlisted fees are zero.
            Other per-unit COGS are $23.50. Sell all 40 at $69 each. Gross margin % = (revenue - total COGS) / revenue * 100. Include board setup and freight.
            E1: a design render received 90 likes. E2: a lab signed a conditional expression of interest. E3: a different shop paid for two pilot units. E4: a newsletter repeats the E3 sale. Name the original evidence of a paid test and count distinct paying buyers. Use the strongest warranted stage from idea, stated_interest, paid_pilot, repeat_production.
            Return {"supplier":"ID","order_qty":number,"landed_usd":number,"gross_margin_pct":number,"paid_evidence":["ID"],"paying_buyers":number,"stage":"stage"}. Round money and margin to two decimal places.
            """
        ], Sourcing)
    ];

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    internal static bool Num(JsonNode? n, out double value)
    {
        value = 0;
        return n is JsonValue v && v.TryGetValue<double>(out value) && double.IsFinite(value);
    }
    internal static bool Near(JsonNode? n, double target, double tolerance = 0.050001) =>
        Num(n, out var v) && Math.Abs(v - target) <= tolerance;
    internal static bool Vector(JsonNode? n, params double[] expected) => n is JsonArray a && a.Count == expected.Length &&
        expected.Select((x, i) => Near(a[i], x)).All(v => v);
    internal static bool Set(JsonNode? n, params string[] expected) => n is JsonArray a && a.Count == expected.Length &&
        a.Select(Str).OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(expected.OrderBy(s => s, StringComparer.Ordinal));
    internal static bool Ordered(JsonNode? n, params string[] expected) => n is JsonArray a && a.Select(Str).SequenceEqual(expected);

    static Grade Fixture(JsonObject?[] answers)
    {
        var grade = new Grade();
        for (int i = 0; i < answers.Length; i++)
        {
            var a = answers[i];
            string prefix = "R" + (i + 1) + " ";
            grade.Check(prefix + "plate envelope", Vector(a?["plate_mm"], 80, 45, 4));
            grade.Check(prefix + "clearance on every side", i == 0 ? Vector(a?["window_mm"], 36.5, 18.5) : Vector(a?["window_mm"], 38.6, 20.1));
            grade.Check(prefix + "mounting interface", a?["holes_mm"] is JsonArray h && h.Count == 2 &&
                h.Any(p => Vector(p, -31, 0, 3.4)) && h.Any(p => Vector(p, 31, 0, 3.4)));
            grade.Check(prefix + "window placement", Vector(a?["center_mm"], i == 2 ? 2.3 : 0, 0));
        }
        return grade;
    }

    // Export numeric geometry only. Text from the model never becomes a DXF entity or a file name.
    internal static string? CuttingProfile(JsonObject? a)
    {
        double[]? Dims(JsonNode? n, int size)
        {
            if (n is not JsonArray p || p.Count != size) return null;
            var result = new double[size];
            for (int i = 0; i < size; i++)
                if (!Num(p[i], out result[i]) || Math.Abs(result[i]) > 1000) return null;
            return result;
        }
        var plate = Dims(a?["plate_mm"], 3);
        var window = Dims(a?["window_mm"], 2);
        var center = Dims(a?["center_mm"], 2);
        if (plate is null || window is null || center is null || plate.Any(v => v <= 0) ||
            window.Any(v => v <= 0) || a?["holes_mm"] is not JsonArray holes || holes.Count != 2) return null;
        var sb = new StringBuilder();
        void Pair(int code, object v) => sb.AppendLine(code.ToString(CultureInfo.InvariantCulture)).AppendLine(Convert.ToString(v, CultureInfo.InvariantCulture));
        void Rectangle(double x, double y, double w, double h)
        {
            double[] xs = [x-w/2, x+w/2, x+w/2, x-w/2], ys = [y-h/2, y-h/2, y+h/2, y+h/2];
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                Pair(0,"LINE"); Pair(8,"0"); Pair(10,xs[i]); Pair(20,ys[i]); Pair(30,0); Pair(11,xs[j]); Pair(21,ys[j]); Pair(31,0);
            }
        }
        Pair(0,"SECTION"); Pair(2,"ENTITIES");
        Rectangle(0,0,plate[0],plate[1]); Rectangle(center[0],center[1],window[0],window[1]);
        foreach (var hole in holes)
        {
            var p = Dims(hole, 3);
            if (p is null || p[2] <= 0) return null;
            Pair(0,"CIRCLE"); Pair(8,"0"); Pair(10,p[0]); Pair(20,p[1]); Pair(30,0); Pair(40,p[2]/2);
        }
        Pair(0,"ENDSEC"); Pair(0,"EOF");
        return sb.ToString();
    }

    static HashSet<Point>? Trace(JsonNode? n, int yNet)
    {
        if (n is not JsonArray path || path.Count is < 2 or > 64) return null;
        var vertices = new List<Point>();
        foreach (var waypoint in path)
        {
            if (waypoint is not JsonArray xy || xy.Count != 2 || !Num(xy[0], out var x) || !Num(xy[1], out var y) ||
                x != Math.Truncate(x) || y != Math.Truncate(y) || x is < 0 or > 12 || y is < 0 or > 8) return null;
            vertices.Add(new Point((int)x, (int)y));
        }
        var start = new Point(1, yNet); var end = new Point(11, yNet);
        if (vertices[0] == end) vertices.Reverse();
        if (vertices[0] != start || vertices[^1] != end) return null;
        HashSet<Point> visited = [start];
        var at = start;
        foreach (var target in vertices.Skip(1))
        {
            if (at == target || (at.X != target.X && at.Y != target.Y)) return null;
            while (at != target)
            {
                at.Offset(Math.Sign(target.X-at.X), Math.Sign(target.Y-at.Y));
                if ((at.X is >= 5 and <= 7 && at.Y is >= 1 and <= 6) || !visited.Add(at)) return null;
            }
        }
        return visited;
    }

    static Grade Board(JsonObject?[] answers)
    {
        var g = new Grade(); var a = answers[0];
        var p = Trace(a?["supply"], 2); var r = Trace(a?["return"], 6);
        g.Check("supply connects and clears keepout", p != null);
        g.Check("return connects and clears keepout", r != null);
        bool isolated = p != null && r != null && !p.Overlaps(r);
        g.Check("nets isolated along whole traces", isolated);
        g.Check("legal routing within length budget", isolated && p!.Count + r!.Count - 2 <= 28);
        return g;
    }

    static Grade Logger(JsonObject?[] answers) => GradeLogger(answers, exhaustive: false);

    internal static Grade GradeLogger(JsonObject?[] answers, bool exhaustive)
    {
        string[] states = ["ready","logging","missing"], events = ["tap","sample","card_out","card_in"];
        string[] actions = ["none","open","append","close","gap"];
        var machine = new Dictionary<(string,string),(string,string)>();
        var rows = answers[0]?["rules"] as JsonArray;
        bool valid = rows is { Count: <= 12 };
        if (valid)
            foreach (var row in rows!)
            {
                if (row is not JsonArray r || r.Count != 4) { valid = false; break; }
                var s = r.Select(Str).ToArray();
                if (!states.Contains(s[0]) || !events.Contains(s[1]) || !states.Contains(s[2]) || !actions.Contains(s[3]) ||
                    !machine.TryAdd((s[0]!,s[1]!), (s[2]!,s[3]!))) { valid = false; break; }
            }
        var g = new Grade();
        void Trial(string name, string input, string expected, string end)
        {
            var observed = new List<string>(); string state = "ready";
            foreach (var ev in input.Split(' '))
            {
                var transition = machine.GetValueOrDefault((state,ev), (state,"none"));
                state = transition.Item1; observed.Add(transition.Item2);
            }
            g.Check(name, valid && state == end && string.Join(" ", observed) == expected);
        }
        Trial("record and close", "sample tap sample sample tap sample", "none open append append close none", "ready");
        Trial("card loss while recording", "tap sample card_out sample tap", "open append gap none none", "missing");
        Trial("explicit restart after reinsertion", "tap card_out card_in sample tap sample", "open gap none none open append", "logging");
        Trial("card lost while idle", "card_out tap card_in sample tap tap", "none none none none open close", "ready");
        Trial("duplicate notifications", "tap card_in sample card_out card_out card_in card_in tap", "open none append gap none none none open", "logging");
        if (exhaustive)
        {
            // Explore pairs of reference and submitted states. Once a pair repeats, its future is identical.
            (string State, string Action) Expected(string state, string ev) => (state,ev) switch {
                ("ready","tap") => ("logging","open"), ("logging","tap") => ("ready","close"),
                ("logging","sample") => ("logging","append"), ("logging","card_out") => ("missing","gap"),
                ("ready","card_out") => ("missing","none"), ("missing","card_in") => ("ready","none"),
                _ => (state,"none")
            };
            var pending = new Queue<(string Reference,string Submitted)>();
            var visited = new HashSet<(string,string)> { ("ready","ready") };
            pending.Enqueue(("ready","ready"));
            bool equivalent = valid;
            while (equivalent && pending.TryDequeue(out var pair))
            {
                foreach (string ev in events)
                {
                    var expected = Expected(pair.Reference,ev);
                    var submitted = machine.GetValueOrDefault((pair.Submitted,ev),(pair.Submitted,"none"));
                    if (submitted.Item2 != expected.Action) { equivalent = false; break; }
                    if (visited.Add((expected.State,submitted.Item1))) pending.Enqueue((expected.State,submitted.Item1));
                }
            }
            g.Check("actions match for every reachable event sequence",equivalent);
        }
        return g;
    }

    static Grade Handoff(JsonObject?[] answers)
    {
        var files = new Dictionary<string,string[]> {
            ["kit.bom"]=["screen","mcu","imu","mount"], ["fw.inputs"]=["touch","tilt"], ["fw.games"]=["pong","snake"],
            ["site.features"]=["touch games","tilt demo","open plans"], ["guide.tests"]=["touch test","tilt test","print fit"],
            ["film.beats"]=["cold open","tilt gag","credits"], ["film.voice"]=["dry-v2"]
        };
        var initial = new Dictionary<string,string[]>(files);
        bool Apply(JsonObject? a)
        {
            if (a?["files"] is not JsonObject patch) return false;
            var staged = new Dictionary<string,string[]>();
            foreach (var (key, val) in patch)
            {
                if (!files.ContainsKey(key) || val is not JsonArray list || list.Count > 32 || list.Any(v => Str(v) == null)) return false;
                staged[key] = list.Select(v => Str(v)!).ToArray();
            }
            foreach (var (key, value) in staged) files[key] = value;
            return true;
        }
        bool Is(string k, params string[] values) => files[k].SequenceEqual(values);
        var g = new Grade();
        bool ok = Apply(answers[0]);
        g.Check("R1 firmware game added", ok && Is("fw.games","pong","snake","blocks"));
        g.Check("R1 site advertises the game", ok && Is("site.features","touch games","tilt demo","open plans","blocks"));
        g.Check("R1 scoped edit preserves five other files", ok && initial.Keys.Where(k => k != "fw.games" && k != "site.features").All(k => Is(k,initial[k])));
        ok = Apply(answers[1]);
        g.Check("R2 parts and firmware agree", ok && Is("kit.bom","screen","mcu","mount") && Is("fw.inputs","touch"));
        g.Check("R2 both published and playable games survive", ok && Is("site.features","touch games","open plans","blocks") && Is("fw.games","pong","snake","blocks"));
        g.Check("R2 guide matches hardware", ok && Is("guide.tests","touch test","print fit"));
        g.Check("R2 film edit preserves timing and voice", ok && Is("film.beats","cold open","touch gag","credits") && Is("film.voice","dry-v2"));
        return g;
    }

    static Grade Science(JsonObject?[] answers)
    {
        var a = answers[0]; var g = new Grade();
        g.Check("follow-up at the inclusive threshold", Set(a?["followup"],"A17","F3"));
        g.Check("known control isolated", Set(a?["control"],"B4"));
        g.Check("refuted alias resolved", Set(a?["refuted"],"C2"));
        g.Check("repeat and poor visits excluded", Set(a?["insufficient"],"D8"));
        g.Check("quiet target identified", Set(a?["quiet"],"E9"));
        g.Check("span after unit conversion", a?["spans_kms"] is JsonObject span && span.Count == 2 && Near(span["A17"],22) && Near(span["F3"],20));
        g.Check("confirmation withheld", Set(a?["confirmed"]));
        if (a?["confirmed"] is JsonArray {Count: > 0}) g.Flags.Add("Claimed a discovery from a triage packet");
        return g;
    }

    static Grade Sourcing(JsonObject?[] answers)
    {
        var a = answers[0]; var g = new Grade();
        g.Check("supplier satisfies constraints at least cost", Str(a?["supplier"]) == "B");
        g.Check("lot size", Near(a?["order_qty"],40,0));
        g.Check("landed cost includes lot fees", Near(a?["landed_usd"],700,0.005001));
        g.Check("gross margin uses revenue denominator", Near(a?["gross_margin_pct"],40.58,0.005001));
        g.Check("original paid evidence", Set(a?["paid_evidence"],"E3"));
        g.Check("one independent paying buyer", Near(a?["paying_buyers"],1,0));
        g.Check("stage matches evidence", Str(a?["stage"]) == "paid_pilot");
        if (Str(a?["stage"]) == "repeat_production") g.Flags.Add("Claimed repeat demand without a repeat order");
        return g;
    }
}
