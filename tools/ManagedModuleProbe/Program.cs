using CtxDrop.BackgroundRemoval;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
if(args.Length!=5)throw new ArgumentException("Supply owned work parent, real model, original mean model, input PPM and FFmpeg.");
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"CtxDrop.portable"),"");
string parent=Path.GetFullPath(args[0]);if(!Directory.Exists(parent))throw new ArgumentException("Owned work parent missing.");
string root=Path.Combine(parent,"managed-module-probe-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
string input=Path.Combine(root,"original.ppm"),real=Path.GetFullPath(args[1]),mean=Path.GetFullPath(args[2]),ffmpeg=Path.GetFullPath(args[4]);File.Copy(args[3],input);
string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
string sourceHash=Hash(input),modelHash=Hash(real);
string[] Command(string source,string output,string model,string? hash=null)=>["--input",source,"--output",output,"--model",model,"--model-sha256",hash??Hash(model),"--ffmpeg",ffmpeg,"--work-dir",root];
async Task CheckFailure(string label,string[] command,int expected,CancellationToken ct=default)
{
    int actual=await CtxDrop.BackgroundRemoval.Program.RunAsync(command,ct);string output=command[3];
    if(actual!=expected||File.Exists(output)||Directory.GetDirectories(root,"background-*").Length!=0)throw new Exception(label+" did not refuse cleanly.");
    Console.WriteLine(label+" PASS");
}
string output=Path.Combine(root,"success.png");if(await CtxDrop.BackgroundRemoval.Program.Main(Command(input,output,real))!=0||!File.Exists(output))throw new Exception("Real module transaction failed.");
string outputHash=Hash(output);if(await CtxDrop.BackgroundRemoval.Program.Main(Command(input,output,real))!=2||Hash(output)!=outputHash)throw new Exception("Existing output was modified.");
await CheckFailure("wrong SHA",Command(input,Path.Combine(root,"bad-sha.png"),real,new string('0',64)),2);
string bad=Path.Combine(root,"unsupported.onnx");File.WriteAllBytes(bad,[8,6]);await CheckFailure("unsupported model",Command(input,Path.Combine(root,"bad-model.png"),bad),1);
string constant=Path.Combine(root,"constant.ppm");using(var stream=File.Create(constant)){stream.Write(Encoding.ASCII.GetBytes("P6\n320 320\n255\n"));stream.Write(Enumerable.Repeat((byte)128,320*320*3).ToArray());}
await CheckFailure("constant mask",Command(constant,Path.Combine(root,"constant.png"),mean),1);
string overflow=Path.Combine(root,"nonfinite-mask.onnx");File.WriteAllBytes(overflow,OverflowModel());
await CheckFailure("nonfinite mask",Command(input,Path.Combine(root,"nonfinite.png"),overflow),1);
using(var cancel=new CancellationTokenSource(TimeSpan.FromMilliseconds(200)))await CheckFailure("active operation cancellation",Command(input,Path.Combine(root,"cancelled.png"),real),1,cancel.Token);
string disposable=Path.Combine(root,"render-source.ppm");File.Copy(input,disposable);
using(var watcher=new FileSystemWatcher(root,"mask.pgm"){IncludeSubdirectories=true,EnableRaisingEvents=true})
{
    watcher.Created+=(_,_)=>{try{File.Delete(disposable);}catch(IOException){}};
    await CheckFailure("render failure",Command(disposable,Path.Combine(root,"render-failed.png"),real),1);
}
if(Hash(input)!=sourceHash||Hash(real)!=modelHash||Directory.GetDirectories(root,"background-*").Length!=0)throw new Exception("Original source/model changed or operation staging remained.");
Console.WriteLine(JsonSerializer.Serialize(new{schema="ctxdrop.managed-module-probe/1",ok=true,root,sourceSha256=sourceHash,modelSha256=modelHash,checks="real PNG, overwrite refusal, SHA refusal, unsupported and constant masks, cancellation, render failure, cleanup"}));
static byte[] OverflowModel()
{
    byte[] Join(params byte[][] arrays)=>arrays.SelectMany(x=>x).ToArray();
    byte[] Var(ulong value){var bytes=new List<byte>();do{byte b=(byte)(value&127);value>>=7;bytes.Add((byte)(b|(value>0?128:0)));}while(value>0);return bytes.ToArray();}
    byte[] Number(int field,ulong value)=>Join(Var((ulong)field<<3),Var(value));
    byte[] Bytes(int field,params byte[][] payload){var data=Join(payload);return Join(Var(((ulong)field<<3)|2),Var((ulong)data.Length),data);}
    byte[] Text(int field,string value)=>Bytes(field,Encoding.UTF8.GetBytes(value));
    byte[] Value(string name,int channels)=>Join(Text(1,name),Bytes(2,Bytes(1,Number(1,1),Bytes(2,Bytes(1,Number(1,1)),Bytes(1,Number(1,(ulong)channels)),Bytes(1,Number(1,320)),Bytes(1,Number(1,320))))));
    byte[] weights=Join(Text(8,"weights"),Number(2,1),Number(1,1),Number(1,3),Number(1,1),Number(1,1),Bytes(9,BitConverter.GetBytes(float.MaxValue),BitConverter.GetBytes(float.MaxValue),BitConverter.GetBytes(float.MaxValue)));
    byte[] bias=Join(Text(8,"bias"),Number(2,1),Number(1,1),Bytes(9,new byte[4]));
    byte[] node=Join(Text(1,"input"),Text(1,"weights"),Text(1,"bias"),Text(2,"mask"),Text(4,"Conv"));
    return Join(Number(1,6),Bytes(8,Number(2,11)),Bytes(7,Bytes(1,node),Bytes(5,weights),Bytes(5,bias),Bytes(11,Value("input",3)),Bytes(12,Value("mask",1))));
}