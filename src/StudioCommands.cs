using System.Security.Cryptography;
using System.Text.Json;

namespace SteveBenchmark;

internal static class StudioCommands
{
    internal static int Run(string[] args)
    {
        if(args.Length<2)throw new ArgumentException("Supply a local Studio JSON file.");
        string file=Path.GetFullPath(args[1]);
        if(args[0]=="--studio-grade")
        {
            if(args.Length<4)throw new ArgumentException("Use --studio-grade PACK JOB_ID REVISION_FILE [REVISION_FILE ...].");
            var pack=StudioPack.Parse(StudioPack.ReadFile(file));
            var job=pack.Entries().SingleOrDefault(x=>x.Entry.Id==args[2]).Job??throw new ArgumentException("Unknown Studio job ID.");
            var paths=args.Skip(3).ToArray();
            if(paths.Length>job.Stages.Length)throw new ArgumentException("More revisions supplied than this job defines.");
            var answers=paths.Select(path=>File.Exists(path)&&new FileInfo(path).Length<=262144?Data.Submission(File.ReadAllText(path)):null).ToArray();
            var (grade,_)=StudioPack.Evaluate(job with {Stages=job.Stages.Take(paths.Length).ToArray()},answers);
            string prefix=$"R{paths.Length} ";
            var fields=grade.Checks.Where(kv=>kv.Key.StartsWith(prefix,StringComparison.Ordinal)).ToDictionary(kv=>kv.Key[prefix.Length..],kv=>kv.Value);
            var flags=grade.Flags.Where(f=>f.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new {fields,flags,accepted=fields.Values.All(v=>v)&&flags.Length==0},Data.Pretty));
            return 0;
        }
        if(args[0]=="--studio-check")
        {
            if(args.Length!=2)throw new ArgumentException("Use --studio-check FILE.");
            var bytes=StudioPack.ReadFile(file);var book=StudioPack.Parse(bytes);
            Console.WriteLine(JsonSerializer.Serialize(book.Manifest(bytes,"file"),Data.Pretty));return 0;
        }
        int seed=RandomNumberGenerator.GetInt32(int.MaxValue),count=1;
        for(int i=2;i<args.Length;i+=2)
        {
            if(i+1>=args.Length||!int.TryParse(args[i+1],out int n)||n<0)throw new ArgumentException("Expected a nonnegative number.");
            if(args[i]=="--orders")count=n;
            else if(args[i]=="--seed")seed=n;
            else throw new ArgumentException("Use --studio-template NEW_FILE [--orders 1..8] [--seed N].");
        }
        var data=JsonSerializer.SerializeToUtf8Bytes(StudioOrders.Generate(seed,count),Data.Pretty);
        _=StudioPack.Parse(data);
        using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);output.Write(data);
        Console.WriteLine($"Exported {count} Studio order(s), seed {seed}, SHA-256 {Data.Hash(data)}.");return 0;
    }
}
