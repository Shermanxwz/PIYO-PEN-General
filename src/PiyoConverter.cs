using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PiyoConverter {
public sealed class Header {
    public string Kind, Version;
    public int Key;
}
public sealed class Receipt {
    public string Source, Output, SourceSha256, OutputSha256, Status, Version;
    public long Bytes;
}
public static class Core {
    public const string Version = "1.0.0";
    public const long Reserve = 64L * 1024 * 1024;
    static readonly byte[] Signature = Hex("c3e8efedf0f4e5e3e87f7f7f7f7f7f7f323032313038313656332e352e302020");
    public static byte[] Hex(string s) { return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i*2, 2), 16)).ToArray(); }
    static int Xor(int b, int key) { return b == 0 || b == 255 || b == key || b == (255 ^ key) ? b : b ^ key; }
    public static uint Encode(uint word, int key) {
        uint n = 0;
        for (int shift = 0; shift < 32; shift += 8) n |= (uint)((Xor(Xor((int)(word >> shift & 255), key), 68) + 2) & 255) << shift;
        return unchecked(n + 0x3523EB8Au);
    }
    public static Header Inspect(byte[] h, long size) {
        if (h.Length < 512 || size < 512 || size % 512 != 0) throw new InvalidDataException("文件不完整：长度必须为 512 的整数倍。");
        if (!h.Skip(448).Take(32).SequenceEqual(Signature)) throw new InvalidDataException("未知文件头，未修改原文件。");
        string version = Encoding.ASCII.GetString(h, 480, 13);
        if (!(new[] { "20210926Ver03", "20220913Ver04", "20251224Ver09" }).Contains(version) || h[493] != 255 || h[494] != 255 || h[495] != 255)
            throw new InvalidDataException("暂不支持的资源版本：" + version);
        uint word = BitConverter.ToUInt32(h, 0);
        int low = Xor((int)((unchecked(word - 0x3523EB8Au) & 255) + 254) & 255, 68);
        int[] candidates = low == 223 ? new[] { 0, 223, 32 } : new[] { 223 ^ low };
        int[] keys = candidates.Where(k => Encode(0x1F1F1FDFu, k) == word).ToArray();
        if (keys.Length != 1) throw new InvalidDataException("资源参数不明确，已跳过。");
        int key = keys[0]; uint mode = BitConverter.ToUInt32(h, 184);
        string kind = mode == Encode(0x1FF33F3Fu, key) ? "bxl" : mode == Encode(0xFFFEFF3Fu, key) ? "bnl" : null;
        if (kind == null || (kind == "bnl" && key == 81)) throw new InvalidDataException("不支持的资源类型或转换参数。");
        return new Header { Kind = kind, Key = key, Version = version };
    }
    public static void LocalPath(string path) {
        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\")) throw new IOException("请使用本机目录，不读取网络盘。");
        DriveInfo drive = new DriveInfo(Path.GetPathRoot(full));
        if (drive.DriveType == DriveType.Network) throw new IOException("不读取网络盘。");
        for (string p = full; !String.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("不跟随链接、云端占位文件或目录联接：" + p);
    }
    public static bool Supported(string path) { string e = Path.GetExtension(path); return e.Equals(".bnl", StringComparison.OrdinalIgnoreCase) || e.Equals(".bxl", StringComparison.OrdinalIgnoreCase); }
    public static byte[] HeaderBytes(Stream stream) {
        byte[] h = new byte[512]; int n = 0, count;
        while (n < 512 && (count = stream.Read(h, n, 512-n)) > 0) n += count;
        if (n != 512) throw new InvalidDataException("文件头不完整。");
        return h;
    }
    public static string Hash(string path) {
        LocalPath(path);
        using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
    }
    public static Receipt Transfer(string source, string destination, bool convert) {
        source = Path.GetFullPath(source); destination = Path.GetFullPath(destination);
        LocalPath(source); LocalPath(destination);
        if (String.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) throw new IOException("输入与输出不能是同一文件。");
        if (!Supported(source) || !Path.GetExtension(destination).Equals(".bxl", StringComparison.OrdinalIgnoreCase)) throw new IOException("只处理 BNL/BXL 文件。");
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        string temp = null;
        try {
            using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                long length = input.Length;
                byte[] header = HeaderBytes(input);
                Header meta = Inspect(header, length);
                if (!convert && meta.Kind != "bxl") throw new InvalidDataException("只能向点读笔导入已校验的 BXL。");
                bool exists = File.Exists(destination);
                DriveInfo drive = new DriveInfo(Path.GetPathRoot(destination));
                if (!exists && drive.DriveFormat.Equals("FAT32", StringComparison.OrdinalIgnoreCase) && length >= 4294967296L) throw new IOException("文件超过 FAT32 单文件上限。");
                if (!exists && drive.AvailableFreeSpace < length + Reserve) throw new IOException("空间不足：写入后须保留至少 64 MiB。");
                FileStream output = null;
                if (!exists) { temp = Path.Combine(Path.GetDirectoryName(destination), ".piyo-"+Guid.NewGuid().ToString("N")+".tmp"); output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                string srcHash, outHash;
                using (output)
                using (SHA256 original = SHA256.Create())
                using (SHA256 transformed = SHA256.Create()) {
                    original.TransformBlock(header, 0, header.Length, header, 0);
                    Buffer.BlockCopy(BitConverter.GetBytes(Encode(0x1FF33F3Fu, meta.Key)), 0, header, 184, 4);
                    transformed.TransformBlock(header, 0, header.Length, header, 0);
                    if (output != null) output.Write(header, 0, header.Length);
                    byte[] buffer = new byte[1024*1024]; int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0) {
                        original.TransformBlock(buffer, 0, n, buffer, 0);
                        transformed.TransformBlock(buffer, 0, n, buffer, 0);
                        if (output != null) output.Write(buffer, 0, n);
                    }
                    original.TransformFinalBlock(new byte[0], 0, 0); transformed.TransformFinalBlock(new byte[0], 0, 0);
                    srcHash = BitConverter.ToString(original.Hash).Replace("-", "").ToLowerInvariant();
                    outHash = BitConverter.ToString(transformed.Hash).Replace("-", "").ToLowerInvariant();
                    if (output != null) output.Flush(true);
                }
                if (exists) {
                    if (new FileInfo(destination).Length != length || Hash(destination) != outHash) throw new IOException("同名文件内容不同，已保留现有文件：" + Path.GetFileName(destination));
                } else {
                    if (Hash(temp) != outHash) throw new IOException("写入后读回校验失败，未发布结果。");
                    // File.Move is exclusive. A concurrent creator cannot be overwritten.
                    File.Move(temp, destination); temp = null;
                }
                return new Receipt { Source=source, Output=destination, Bytes=length, SourceSha256=srcHash, OutputSha256=outHash, Status=exists ? "identical" : "created", Version=meta.Version };
            }
        } finally { if (temp != null && File.Exists(temp)) File.Delete(temp); }
    }
    // Only this explicit inbox and its immediate subdirectories. Never follow links.
    public static List<string> InboxFiles(string inbox) {
        LocalPath(inbox); List<string> files = new List<string>();
        List<string> dirs = new List<string> { inbox };
        foreach (string dir in Directory.EnumerateDirectories(inbox)) {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0) dirs.Add(dir);
            if (dirs.Count > 100) throw new IOException("子文件夹过多，请分批放入（最多 100 个）。");
        }
        int examined = 0;
        foreach (string dir in dirs) foreach (string file in Directory.EnumerateFiles(dir)) {
            if (++examined > 3000) throw new IOException("待转换文件过多，请分批处理（最多 3000 个）。");
            if (Supported(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0) files.Add(file);
        }
        return files;
    }
    public static string PenDirectory() {
        List<string> pens = new List<string>();
        foreach (DriveInfo d in DriveInfo.GetDrives()) {
            try {
                if (d.DriveType != DriveType.Removable || !d.IsReady || !d.VolumeLabel.Trim().Equals("PIYO PEN", StringComparison.OrdinalIgnoreCase)) continue;
                string target = Path.Combine(d.RootDirectory.FullName, "点读课本");
                if (Directory.Exists(target)) { LocalPath(target); pens.Add(target); }
            } catch (IOException) { }
        }
        if (pens.Count != 1) throw new IOException(pens.Count == 0 ? "未找到点读笔。请连接 PIYO PEN，确认存在“点读课本”文件夹。" : "检测到多支点读笔，请只连接一支。");
        return pens[0];
    }
}
public sealed class CacheEntry {
    public string Input, Output, Status, Error;
    public long Size, Ticks, OutputSize, OutputTicks;
}
public sealed class Processor {
    public readonly string Root, Inbox, Output, Records;
    readonly string statePath;
    Dictionary<string, CacheEntry> state;
    readonly Dictionary<string,string> observed = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly Action<string> notify;
    public Processor(string root, Action<string> notify) {
        Root=root; Inbox=Path.Combine(root,"待转换"); Output=Path.Combine(root,"已转换"); Records=Path.Combine(root,"记录"); this.notify=notify;
        Core.LocalPath(root);
        foreach(string d in new[]{Inbox,Output,Records}) { Core.LocalPath(d); Directory.CreateDirectory(d); }
        statePath=Path.Combine(Records,"state.json"); state=new Dictionary<string,CacheEntry>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(statePath)) try {
            foreach(CacheEntry e in new JavaScriptSerializer().Deserialize<List<CacheEntry>>(File.ReadAllText(statePath,Encoding.UTF8))) state[e.Input]=e;
        } catch(Exception ex) { Log("状态记录读取失败，将重新校验："+ex.Message); }
        // Clean only our stale transaction files, never user resources.
        foreach(string f in Directory.EnumerateFiles(Output,".piyo-*.tmp")) {
            Guid id; string name=Path.GetFileNameWithoutExtension(f);
            if (name.Length==38 && Guid.TryParseExact(name.Substring(6),"N",out id) && (File.GetAttributes(f)&FileAttributes.ReparsePoint)==0 && File.GetLastWriteTimeUtc(f)<DateTime.UtcNow.AddDays(-1)) File.Delete(f);
        }
    }
    public void Log(string text) {
        string line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+text;
        string path=Path.Combine(Records,"运行日志.txt");
        if(File.Exists(path) && new FileInfo(path).Length>2*1024*1024) File.WriteAllLines(path,File.ReadAllLines(path,Encoding.UTF8).Reverse().Take(1000).Reverse(),Encoding.UTF8);
        File.AppendAllText(path,line+Environment.NewLine,Encoding.UTF8); if(notify!=null) notify(line);
    }
    void Save() {
        string temp=statePath+".tmp";
        File.WriteAllText(temp,new JavaScriptSerializer().Serialize(state.Values.ToArray()),Encoding.UTF8);
        if(File.Exists(statePath)) File.Replace(temp,statePath,null); else File.Move(temp,statePath);
    }
    public void RetryErrors() { foreach(string k in state.Keys.ToArray()) if(state[k].Status=="error") state.Remove(k); }
    public int Scan(bool immediate) {
        List<string> files=Core.InboxFiles(Inbox); int errors=0; bool changed=false;
        foreach(string k in state.Keys.ToArray()) if(!files.Contains(k)) { state.Remove(k); changed=true; }
        foreach(string k in observed.Keys.ToArray()) if(!files.Contains(k)) observed.Remove(k);
        foreach(string f in files) {
            FileInfo info=new FileInfo(f); string sig=info.Length+":"+info.LastWriteTimeUtc.Ticks;
            string old; bool stable=observed.TryGetValue(f,out old) && old==sig; observed[f]=sig;
            if(!immediate && (!stable || info.LastWriteTimeUtc>DateTime.UtcNow.AddSeconds(-10))) continue;
            CacheEntry prev;
            if(state.TryGetValue(f,out prev) && prev.Size==info.Length && prev.Ticks==info.LastWriteTimeUtc.Ticks) {
                if(prev.Status=="error") { errors++; continue; }
                FileInfo o=new FileInfo(prev.Output);
                if(o.Exists && o.Length==prev.OutputSize && o.LastWriteTimeUtc.Ticks==prev.OutputTicks) continue;
            }
            CacheEntry item=new CacheEntry { Input=f,Size=info.Length,Ticks=info.LastWriteTimeUtc.Ticks };
            try {
                string target=Path.Combine(Output,Path.GetFileNameWithoutExtension(f)+".bxl");
                Receipt receipt=Core.Transfer(f,target,true); FileInfo o=new FileInfo(target);
                item.Output=target; item.OutputSize=o.Length; item.OutputTicks=o.LastWriteTimeUtc.Ticks; item.Status=receipt.Status;
                Log((receipt.Status=="identical" ? "相同文件已跳过：" : "转换并读回校验完成：")+Path.GetFileName(f));
                WriteReceipt(receipt,"convert");
            } catch(IOException ex) {
                // Locked/incomplete copies may become ready without changing timestamps; retry them later.
                if((ex.HResult & 65535)==32 || (ex.HResult & 65535)==33) { Log("文件仍被占用，稍后重试："+Path.GetFileName(f)); continue; }
                item.Status="error"; item.Error=ex.Message; errors++; Log(Path.GetFileName(f)+"："+ex.Message);
            } catch(Exception ex) { item.Status="error"; item.Error=ex.Message; errors++; Log(Path.GetFileName(f)+"："+ex.Message); }
            state[f]=item; changed=true;
        }
        if(changed) Save(); return errors;
    }
    void WriteReceipt(Receipt r,string kind) {
        // One small receipt per output/operation, rather than unbounded per-run history.
        string name=Path.GetFileName(r.Output)+"."+kind+".json";
        File.WriteAllText(Path.Combine(Records,name),new JavaScriptSerializer().Serialize(r),Encoding.UTF8);
    }
    public string Import() {
        string target=Core.PenDirectory(); int added=0,same=0,errors=0;
        string[] files=Directory.GetFiles(Output,"*.bxl");
        if(files.Length>3000) throw new IOException("已转换文件过多，请分批导入。");
        foreach(string f in files) {
            try {
                if(Core.PenDirectory()!=target) throw new IOException("设备连接发生变化，请重新导入。");
                Receipt r=Core.Transfer(f,Path.Combine(target,Path.GetFileName(f)),false);
                WriteReceipt(r,"import"); if(r.Status=="identical") same++; else added++;
                Log((r.Status=="identical" ? "笔内已有相同内容：" : "已导入并读回校验：")+Path.GetFileName(f));
            } catch(Exception ex) { errors++; Log("导入跳过 "+Path.GetFileName(f)+"："+ex.Message); }
        }
        return "导入完成：新增 "+added+"，相同跳过 "+same+"，异常 "+errors+"。使用完请安全弹出点读笔。";
    }
    public void AddFiles(string[] files) {
        foreach(string f in files) {
            try {
                if(!Core.Supported(f)) { Log("请先解压，只添加 BNL/BXL："+Path.GetFileName(f)); continue; }
                Core.LocalPath(f);
                string dest=Path.Combine(Inbox,Path.GetFileName(f));
                if(Path.GetFullPath(f).Equals(Path.GetFullPath(dest),StringComparison.OrdinalIgnoreCase)) continue;
                if(File.Exists(dest)) {
                    if(Core.Hash(f)==Core.Hash(dest)) { Log("待转换中已有："+Path.GetFileName(f)); continue; }
                    throw new IOException("待转换中存在同名不同内容，请先移走或改名。");
                }
                using(FileStream input=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace<input.Length+Core.Reserve) throw new IOException("电脑空间不足。");
                    string temp=dest+".copy-"+Guid.NewGuid().ToString("N");
                    try { using(FileStream output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { input.CopyTo(output); output.Flush(true); } File.Move(temp,dest); }
                    finally { if(File.Exists(temp)) File.Delete(temp); }
                }
                Log("已添加："+Path.GetFileName(f));
            } catch(Exception ex) { Log("添加失败："+ex.Message); }
        }
    }
}
public sealed class MainWindow : Form {
    readonly Processor processor;
    readonly BackgroundWorker worker=new BackgroundWorker();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
    readonly ListBox log=new ListBox(); readonly Label status=new Label();
    readonly NotifyIcon tray=new NotifyIcon(); readonly bool silent;
    readonly EventWaitHandle showEvent; readonly System.Windows.Forms.Timer showTimer=new System.Windows.Forms.Timer();
    bool quit;
    public MainWindow(string root,bool silent,EventWaitHandle showEvent) {
        this.silent=silent; this.showEvent=showEvent; Text="小猴点读转换"; Size=new Size(800,530); MinimumSize=new Size(650,420); StartPosition=FormStartPosition.CenterScreen; Font=new Font("Microsoft YaHei UI",10);
        FlowLayoutPanel buttons=new FlowLayoutPanel { Dock=DockStyle.Top,Height=92,Padding=new Padding(8),AutoSize=false };
        AddButton(buttons,"添加资源",delegate { using(OpenFileDialog d=new OpenFileDialog { Filter="点读资源|*.bnl;*.bxl",Multiselect=true }) if(d.ShowDialog()==DialogResult.OK) Run("add",d.FileNames); });
        AddButton(buttons,"打开待转换",delegate { OpenFolder(processor.Inbox); });
        AddButton(buttons,"打开已转换",delegate { OpenFolder(processor.Output); });
        AddButton(buttons,"立即检查 / 重试",delegate { Run("retry",null); });
        AddButton(buttons,"导入点读笔",delegate { Run("import",null); });
        AddButton(buttons,"查看说明",delegate { System.Diagnostics.Process.Start(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"使用说明.txt")); });
        Label intro=new Label { Dock=DockStyle.Top,Height=70,Padding=new Padding(12,8,8,0),Text="放入“待转换”后自动生成 BXL；原文件保留。压缩包请先解压。\r\n转换后点击“导入点读笔”，只新增文件；同名冲突不覆盖。\r\n关闭窗口后托盘继续工作；右键托盘可退出。" };
        log.Dock=DockStyle.Fill; log.HorizontalScrollbar=true;
        status.Dock=DockStyle.Bottom; status.Height=34; status.Padding=new Padding(8); status.Text="自动转换已开启，每 10 秒检查一次待转换文件夹。";
        Controls.Add(log); Controls.Add(status); Controls.Add(buttons); Controls.Add(intro);
        processor=new Processor(root,AppendLog);
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e) {
            object[] request=(object[])e.Argument; string mode=(string)request[0];
            if(mode=="add") processor.AddFiles((string[])request[1]);
            if(mode=="retry") processor.RetryErrors();
            int errors=processor.Scan(mode!="auto");
            e.Result=mode=="import" ? processor.Import() : errors>0 ? "有 "+errors+" 项需处理，请查看日志；更改文件后会自动重试。" : "自动转换已开启 · 最近检查 "+DateTime.Now.ToString("HH:mm:ss");
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e) { if(e.Error!=null) { status.Text="检查失败："+e.Error.Message; AppendLog(status.Text); } else status.Text=(string)e.Result; };
        timer.Interval=10000; timer.Tick+=delegate { Run("auto",null); };
        tray.Icon=SystemIcons.Application; tray.Text="小猴点读转换 · 自动转换已开启"; tray.Visible=true;
        ContextMenuStrip menu=new ContextMenuStrip(); menu.Items.Add("打开转换工具",null,delegate { Restore(); }); menu.Items.Add("打开待转换",null,delegate { OpenFolder(processor.Inbox); });
        menu.Items.Add("退出自动转换",null,delegate { if(worker.IsBusy) { Restore(); MessageBox.Show("正在校验文件，请完成后再退出。"); return; } quit=true; Close(); }); tray.ContextMenuStrip=menu; tray.DoubleClick+=delegate { Restore(); };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) { if(!quit && e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; Hide(); } };
        showTimer.Interval=500; showTimer.Tick+=delegate { if(this.showEvent.WaitOne(0)) Restore(); };
        FormClosed+=delegate { timer.Stop(); showTimer.Stop(); tray.Visible=false; tray.Dispose(); };
        Shown+=delegate { timer.Start(); showTimer.Start(); Run("auto",null); if(silent) Hide(); };
        AllowDrop=true; DragEnter+=delegate(object s,DragEventArgs e) { if(e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy; }; DragDrop+=delegate(object s,DragEventArgs e) { Run("add",(string[])e.Data.GetData(DataFormats.FileDrop)); };
    }
    void AddButton(FlowLayoutPanel panel,string text,EventHandler click) { Button b=new Button { Text=text,AutoSize=true,Height=33,Margin=new Padding(4) }; b.Click+=click; panel.Controls.Add(b); }
    void OpenFolder(string p) { System.Diagnostics.Process.Start("explorer.exe","\""+p+"\""); }
    void Restore() { Show(); WindowState=FormWindowState.Normal; Activate(); }
    void AppendLog(string s) { if(IsDisposed) return; if(InvokeRequired) { BeginInvoke((Action<string>)AppendLog,s); return; } log.Items.Add(s); while(log.Items.Count>300) log.Items.RemoveAt(0); log.TopIndex=log.Items.Count-1; }
    void Run(string mode,string[] files) { if(worker.IsBusy) { if(mode!="auto") MessageBox.Show("正在处理文件，请稍候。"); return; } if(mode!="auto") status.Text="正在处理并校验，请勿拔出点读笔……"; worker.RunWorkerAsync(new object[]{mode,files}); }
}
public static class Program {
    public static string DefaultRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"小猴点读转换"); } }
    public static string Option(string[] args,string name,string fallback) { int i=Array.IndexOf(args,name); return i>=0 && i+1<args.Length ? args[i+1] : fallback; }
    [STAThread] public static int Main(string[] args) {
        try {
            if(args.Contains("--self-test")) return SelfTests.Run(Option(args,"--report","self-test.json"),Option(args,"--fixtures",null));
            string root=Option(args,"--root",DefaultRoot);
            bool owned;
            using(Mutex mutex=new Mutex(true,"Local\\PiyoConverter_"+Environment.UserName,out owned))
            using(EventWaitHandle show=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\PiyoConverterShow_"+Environment.UserName)) {
                if(!owned) { if(args.Contains("--once")) return 2; if(!args.Contains("--quiet")) show.Set(); return 0; }
                if(args.Contains("--once")) { Processor p=new Processor(root,null); int failures=p.Scan(true); File.WriteAllText(Option(args,"--report",Path.Combine(root,"记录","once-result.json")),"{\"errors\":"+failures+"}"); return failures==0 ? 0:1; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainWindow(root,args.Contains("--quiet"),show));
            }
            return 0;
        } catch(Exception ex) { if(args.Contains("--self-test") || args.Contains("--once")) File.WriteAllText(Option(args,"--report",Path.Combine(Path.GetTempPath(),"piyo-error.txt")),ex.ToString()); else MessageBox.Show(ex.Message,"小猴点读转换"); return 1; }
    }
}
}
