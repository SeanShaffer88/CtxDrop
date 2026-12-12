using CtxDrop.BackgroundRemoval.Managed;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

if(args.Length!=2)throw new ArgumentException("Supply exact local model and baseline folder.");
string model=Path.GetFullPath(args[0]),baseline=Path.GetFullPath(args[1]);
string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(model)));if(!hash.Equals("309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8",StringComparison.OrdinalIgnoreCase))throw new Exception("Qualification model SHA mismatch.");
float[] Read(string file)=>MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(Path.Combine(baseline,file))).ToArray();
float[] input=Read("input.f32"),expected=Read("first-mask.f32");byte[] alpha=File.ReadAllBytes(Path.Combine(baseline,"alpha.u8"));
byte[] ppm=File.ReadAllBytes(Path.Combine(baseline,"original-foreground.ppm"));var preprocessed=CtxDrop.BackgroundRemoval.Program.Preprocess(ppm[^307200..]);if(!preprocessed.SequenceEqual(input))throw new Exception("Preprocessing differs from saved float32 input.");
var clock=Stopwatch.StartNew();using var session=ManagedMaskModel.Load(model);double load=clock.Elapsed.TotalSeconds;
Console.WriteLine(JsonSerializer.Serialize(new{phase="compiled",load,arenaBytes=session.Plan.ArenaElements*4L,ownedNumericalBytes=session.OwnedNumericalBytes,workers=session.WorkerCount,simd=Vector<float>.Count,nodes=session.Plan.Nodes.Length,flops=session.Plan.ConvolutionFlops}));
var times=new List<double>();double largest=0,sum=0,alphaSum=0;int alphaMax=0;
for(int repeat=0;repeat<4;repeat++)
{
    clock.Restart();var actual=session.Evaluate(input);times.Add(clock.Elapsed.TotalSeconds);
    if(actual.Length!=expected.Length)throw new Exception("Mask length mismatch.");
    largest=0;sum=0;alphaSum=0;alphaMax=0;float minimum=actual.Min(),maximum=actual.Max();
    for(int i=0;i<actual.Length;i++)
    {
        double diff=Math.Abs(actual[i]-expected[i]);largest=Math.Max(largest,diff);sum+=diff;
        int value=Math.Clamp((int)Math.Round((actual[i]-minimum)/(maximum-minimum)*255),0,255),ad=Math.Abs(value-alpha[i]);alphaSum+=ad;alphaMax=Math.Max(alphaMax,ad);
    }
    Console.WriteLine(JsonSerializer.Serialize(new{phase="evaluated",repeat,seconds=times[^1],maximumError=largest,meanError=sum/actual.Length,alphaMeanError=alphaSum/actual.Length,alphaMaximumError=alphaMax,privateBytes=Process.GetCurrentProcess().PrivateMemorySize64,workingSet=Environment.WorkingSet,peakWorkingSet=Process.GetCurrentProcess().PeakWorkingSet64,handles=Process.GetCurrentProcess().HandleCount,threads=Process.GetCurrentProcess().Threads.Count}));
    if(largest>5e-4||sum/actual.Length>5e-5||alphaSum/actual.Length>.25||alphaMax>2)throw new Exception("Fixed numerical tolerance failed.");
}
long owned=session.OwnedNumericalBytes;var process=Process.GetCurrentProcess();int handlesBefore=process.HandleCount,threadsBefore=process.Threads.Count;
for(int repeat=0;repeat<3;repeat++){session.Evaluate(input);if(session.OwnedNumericalBytes!=owned)throw new Exception("Retained numerical buffers grew.");}
GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();process.Refresh();
Console.WriteLine(JsonSerializer.Serialize(new{phase="lifetime",ownedNumericalBytes=session.OwnedNumericalBytes,handlesBefore,handlesAfter=process.HandleCount,threadsBefore,threadsAfter=process.Threads.Count,peakWorkingSet=process.PeakWorkingSet64,sampledPrivateBytes=process.PrivateMemorySize64}));
if(process.HandleCount>handlesBefore+4||process.Threads.Count>threadsBefore+4)throw new Exception("Repeated inference handle/thread growth.");
if(times.Skip(1).Order().ElementAt(1)>30)throw new Exception("Warm evaluation performance target failed.");
using var cancel=new CancellationTokenSource();var cancellation=Task.Run(()=>{Thread.Sleep(25);cancel.Cancel();});clock.Restart();bool stopped=false;
try{session.Evaluate(input,cancel.Token);}catch(OperationCanceledException){stopped=true;}await cancellation;
Console.WriteLine(JsonSerializer.Serialize(new{phase="cancelled",stopped,latencyMilliseconds=clock.Elapsed.TotalMilliseconds-25}));if(!stopped||clock.Elapsed.TotalMilliseconds-25>250)throw new Exception("Mid-inference cancellation target failed.");
using(var concurrentCancel=new CancellationTokenSource())
{
    var active=Task.Run(()=>session.Evaluate(input,concurrentCancel.Token));var state=typeof(ManagedMaskModel).GetField("state",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
    if(!SpinWait.SpinUntil(()=>(int)state.GetValue(session)! ==1,1000))throw new Exception("Evaluation did not start.");
    bool refused=false,disposeRefused=false;try{session.Evaluate(input);}catch(InvalidOperationException){refused=true;}
    try{session.Dispose();}catch(InvalidOperationException){disposeRefused=true;}
    concurrentCancel.Cancel();try{await active;}catch(OperationCanceledException){}
    if(!refused||!disposeRefused)throw new Exception("Concurrent evaluation/disposal was not refused.");
    Console.WriteLine("Concurrent evaluation/disposal refusal PASS");
}
session.Dispose();if(session.OwnedNumericalBytes!=0)throw new Exception("Disposed model retains numerical buffers.");
Console.WriteLine("Managed real-model qualification PASS");