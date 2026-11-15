using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace PiyoConverter {
public sealed class Vector { public int Key; public uint Word, Expected; }
public sealed class SelfTests {
    readonly List<object> results=new List<object>(); int failed;
    void Test(string name,Action run) { try { run(); results.Add(new { name=name,passed=true }); } catch(Exception ex) { failed++; results.Add(new {name=name,passed=false,error=ex.ToString()}); } }
    static void Require(bool value,string message) { if(!value) throw new Exception(message); }
    static void Reject(Action run) { bool rejected=false; try { run(); } catch(IOException) { rejected=true; } catch(InvalidDataException) { rejected=true; } Require(rejected,"Expected explicit rejection"); }
    static byte[] Sample(int key,string version,bool bnl) {
        byte[] data=Enumerable.Range(0,1536).Select(i=>(byte)((i*37+17)%256)).ToArray();
        Buffer.BlockCopy(BitConverter.GetBytes(Core.Encode(0x1F1F1FDFu,key)),0,data,0,4);
        Buffer.BlockCopy(BitConverter.GetBytes(Core.Encode(bnl ? 0xFFFEFF3Fu : 0x1FF33F3Fu,key)),0,data,184,4);
        Buffer.BlockCopy(Core.Hex("c3e8efedf0f4e5e3e87f7f7f7f7f7f7f323032313038313656332e352e302020"),0,data,448,32);
        Buffer.BlockCopy(Encoding.ASCII.GetBytes(version),0,data,480,13); data[493]=data[494]=data[495]=255;
        return data;
    }
    public static int Run(string report,string fixtures) {
        SelfTests test=new SelfTests(); string root=Path.Combine(Path.GetTempPath(),"PiyoTests-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { test.Execute(root,fixtures); }
        finally { Directory.Delete(root,true); }
        File.WriteAllText(report,new JavaScriptSerializer().Serialize(new { version=Core.Version,passed=test.results.Count-test.failed,failed=test.failed,tests=test.results }),Encoding.UTF8);
        return test.failed==0 ? 0:1;
    }
    void Execute(string root,string fixtures) {
        Test("768 independent Python encoding vectors",delegate {
            Vector[] vectors=new JavaScriptSerializer().Deserialize<Vector[]>(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"vectors.json")));
            Require(vectors.Length==768,"vector count"); foreach(Vector v in vectors) Require(Core.Encode(v.Word,v.Key)==v.Expected,"vector mismatch key="+v.Key);
        });
        foreach(string version in new[]{"20210926Ver03","20220913Ver04","20251224Ver09"}) foreach(int key in new[]{123,214}) {
            string v=version; int k=key;
            Test("conversion "+v+" key "+k,delegate {
                string src=Path.Combine(root,v+k+".bnl"),dst=Path.ChangeExtension(src,".bxl"); byte[] data=Sample(k,v,true); File.WriteAllBytes(src,data);
                Receipt r=Core.Transfer(src,dst,true); byte[] converted=File.ReadAllBytes(dst);
                Require(Core.Inspect(converted,converted.Length).Kind=="bxl","output kind");
                Require(data.Take(184).SequenceEqual(converted.Take(184)) && data.Skip(188).SequenceEqual(converted.Skip(188)),"unexpected changes");
                Require(File.ReadAllBytes(src).SequenceEqual(data),"source modified"); Require(Core.Hash(dst)==r.OutputSha256,"hash");
                DateTime when=File.GetLastWriteTimeUtc(dst); Require(Core.Transfer(src,dst,true).Status=="identical","duplicate"); Require(File.GetLastWriteTimeUtc(dst)==when,"duplicate rewrite");
                byte[] conflict=(byte[])converted.Clone(); conflict[900]^=1; File.WriteAllBytes(dst,conflict); Reject(delegate { Core.Transfer(src,dst,true); }); Require(File.ReadAllBytes(dst).SequenceEqual(conflict),"overwritten conflict");
            });
        }
        Test("verified BXL passthrough and import",delegate {
            string a=Path.Combine(root,"ready.bxl"),b=Path.Combine(root,"ready-copy.bxl"),c=Path.Combine(root,"imported.bxl"); File.WriteAllBytes(a,Sample(123,"20220913Ver04",false));
            Core.Transfer(a,b,true); Core.Transfer(b,c,false); Require(Core.Hash(a)==Core.Hash(c),"passthrough changed bytes");
        });
        Test("invalid and unsupported inputs cannot create output",delegate {
            List<byte[]> invalid=new List<byte[]> {new byte[0],new byte[513],new byte[512],Sample(123,"20261115Ver99",true),Sample(81,"20220913Ver04",true)};
            byte[] bad=Sample(123,"20220913Ver04",true); bad[184]^=97; invalid.Add(bad);
            foreach(byte[] bytes in invalid) { string s=Path.Combine(root,"invalid.bnl"),o=Path.Combine(root,"invalid.bxl"); File.WriteAllBytes(s,bytes); Reject(delegate { Core.Transfer(s,o,true); }); Require(!File.Exists(o),"published invalid output"); Require(File.ReadAllBytes(s).SequenceEqual(bytes),"source mutated"); }
        });
        Test("raw BNL cannot be imported",delegate {
            string s=Path.Combine(root,"raw.bnl"),o=Path.Combine(root,"raw.bxl"); File.WriteAllBytes(s,Sample(123,"20220913Ver04",true)); Reject(delegate { Core.Transfer(s,o,false); }); Require(!File.Exists(o),"raw imported");
        });
        Test("same input/output rejected",delegate { string s=Path.Combine(root,"ready.bxl"); string hash=Core.Hash(s); Reject(delegate { Core.Transfer(s,s,true); }); Require(Core.Hash(s)==hash,"self overwrite"); });
        Test("locked source waits without partial result",delegate {
            string s=Path.Combine(root,"locked.bnl"),o=Path.Combine(root,"locked.bxl"); File.WriteAllBytes(s,Sample(123,"20220913Ver04",true));
            using(FileStream f=new FileStream(s,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Reject(delegate { Core.Transfer(s,o,true); }); Require(!File.Exists(o),"partial publication");
        });
        Test("watcher stability, deduplication and restart",delegate {
            Processor p=new Processor(Path.Combine(root,"watch"),null); string src=Path.Combine(p.Inbox,"book.bnl"),dst=Path.Combine(p.Output,"book.bxl"); File.WriteAllBytes(src,Sample(123,"20220913Ver04",true)); File.SetLastWriteTimeUtc(src,DateTime.UtcNow.AddMinutes(-1));
            p.Scan(false); Require(!File.Exists(dst),"converted before two stable observations"); p.Scan(false); Require(File.Exists(dst),"not converted");
            DateTime timestamp=File.GetLastWriteTimeUtc(dst); new Processor(p.Root,null).Scan(true); Require(File.GetLastWriteTimeUtc(dst)==timestamp,"restart rewrote file");
            File.Delete(dst); p.Scan(true); Require(File.Exists(dst),"missing output not recovered");
        });
        Test("unknown version is visible and retried after input change",delegate {
            Processor p=new Processor(Path.Combine(root,"retry"),null); string s=Path.Combine(p.Inbox,"unknown.bnl"); File.WriteAllBytes(s,Sample(123,"20990101Ver99",true)); Require(p.Scan(true)==1,"unknown false pass");
            Require(File.ReadAllText(Path.Combine(p.Records,"state.json")).Contains("error"),"missing error state");
            File.WriteAllBytes(s,Sample(123,"20220913Ver04",true)); File.SetLastWriteTimeUtc(s,DateTime.UtcNow.AddMinutes(-5)); Require(p.Scan(true)==0 && File.Exists(Path.Combine(p.Output,"unknown.bxl")),"change not retried");
        });
        Test("stale private temp cleanup, originals preserved",delegate {
            string dir=Path.Combine(root,"cleanup"),outDir=Path.Combine(dir,"已转换"); Directory.CreateDirectory(outDir);
            string own=Path.Combine(outDir,".piyo-"+Guid.NewGuid().ToString("N")+".tmp"),other=Path.Combine(outDir,"user.tmp"); File.WriteAllText(own,"partial"); File.WriteAllText(other,"keep"); File.SetLastWriteTimeUtc(own,DateTime.UtcNow.AddDays(-2)); new Processor(dir,null); Require(!File.Exists(own) && File.Exists(other),"cleanup scope");
        });
        Test("no transaction leftovers",delegate { Require(Directory.GetFiles(root,".piyo-*.tmp",SearchOption.AllDirectories).Length==0,"temporary files leaked"); });
        if(fixtures!=null) {
            Test("real A381 equals official BXL byte for byte",delegate {
                string src=Path.Combine(fixtures,"a381.bnl"),official=Path.Combine(fixtures,"official-a381.bxl"),dst=Path.Combine(root,"a381.bxl");
                Require(Core.Hash(src)=="32840084ac8b53651a590d23b76bb3a734752ff75908089aebe74edf064d5806","source fixture hash");
                Receipt r=Core.Transfer(src,dst,true); Require(r.OutputSha256=="b147425c9301e9dca63e38bf8976ec13ab8413350c7cc07b819fbcfd2dbfa365" && Core.Hash(official)==r.OutputSha256,"official fixture mismatch");
            });
            if(File.Exists(Path.Combine(fixtures,"S100.bnl"))) Test("real S100 equals physically verified resource",delegate {
                Receipt r=Core.Transfer(Path.Combine(fixtures,"S100.bnl"),Path.Combine(root,"S100.bxl"),true);
                Require(r.SourceSha256=="7a7c63f19405cb94aa5c0e9e66187ea0c774dc291503424000f14afa10cbefea" && r.OutputSha256=="2c8de209a1376ecf4651ae14246f04af25524fc9162aa3bd5443cd9b0c0648ef","S100 mismatch");
            });
        }
    }
}

}
