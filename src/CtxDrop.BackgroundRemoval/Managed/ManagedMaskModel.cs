namespace CtxDrop.BackgroundRemoval.Managed;

/// <summary>A fixed-profile evaluator with one bounded arena and explicit, nonconcurrent evaluation lifetime.</summary>
internal sealed class ManagedMaskModel:IDisposable
{
    CompiledPlan? plan;float[]? arena;float[][]? scratch;int state;
    internal CompiledPlan Plan=>plan??throw new ObjectDisposedException(nameof(ManagedMaskModel));
    internal int WorkerCount=>scratch?.Length??0;
    internal long OwnedNumericalBytes=>(plan?.ArenaElements*4L??0)+(plan?.WeightBytes??0)+(scratch?.Sum(x=>x.LongLength*4)??0);
    ManagedMaskModel(CompiledPlan plan)
    {
        this.plan=plan;arena=new float[plan.ArenaElements];int workers=Math.Min(4,Math.Max(1,Environment.ProcessorCount));
        scratch=Enumerable.Range(0,workers).Select(_=>new float[TensorKernels.MaximumK*TensorKernels.Tile]).ToArray();
    }
    internal static ManagedMaskModel Load(string frozenModelPath,CancellationToken ct=default,string? expectedSha256=null)
    {
        using var file=new FileStream(frozenModelPath,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length is <1 or >OnnxReader.MaximumBytes)throw OnnxReader.Bad("Model exceeds the 16 MiB profile limit.");
        byte[] bytes=new byte[checked((int)file.Length)];
        for(int position=0;position<bytes.Length;){ct.ThrowIfCancellationRequested();int count=file.Read(bytes,position,Math.Min(65536,bytes.Length-position));if(count==0)throw new EndOfStreamException();position+=count;}
        ct.ThrowIfCancellationRequested();
        if(file.Length!=bytes.Length)throw OnnxReader.Bad("The model changed during its bounded read.");
        if(expectedSha256 is not null&&!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Equals(expectedSha256,StringComparison.OrdinalIgnoreCase))throw OnnxReader.Bad("The frozen model SHA-256 changed before parsing.");
        return new(ModelCompiler.Compile(OnnxReader.Read(bytes,ct),ct));
    }
    internal float[] Evaluate(ReadOnlySpan<float> input,CancellationToken ct=default)
    {
        if(Interlocked.CompareExchange(ref state,1,0)!=0)throw new InvalidOperationException("The model is disposed or already evaluating.");
        try
        {
            var plan=this.plan!;
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(120));var token=deadline.Token;
            if(input.Length!=plan.Input.Elements)throw new ArgumentException("Expected a fixed 1x3x320x320 input.");
            foreach(float value in input)if(!float.IsFinite(value))throw OnnxReader.Bad("Nonfinite input tensor.");
            input.CopyTo(arena!.AsSpan(plan.Input.Offset,input.Length));
            foreach(var node in plan.Nodes)
            {
                token.ThrowIfCancellationRequested();switch(node.Node.Op)
                {
                    case "Conv":TensorKernels.Conv(arena!,node,scratch!,token);break;
                    case "Relu":case "Sigmoid":case "Add":TensorKernels.Elementwise(arena!,node,token);break;
                    case "Concat":TensorKernels.Concat(arena!,node,token);break;
                    case "MaxPool":TensorKernels.Pool(arena!,node,token);break;
                    case "Resize":TensorKernels.Resize(arena!,node,token);break;
                    case "ReduceMean":TensorKernels.Mean(arena!,node,token);break;
                    default:throw OnnxReader.Bad("Unexpected dynamic operator.");
                }
            }
            token.ThrowIfCancellationRequested();var result=arena!.AsSpan(plan.Output.Offset,plan.Output.Elements).ToArray();
            if(result.Any(x=>!float.IsFinite(x)))throw OnnxReader.Bad("Nonfinite model output.");return result;
        }
        finally{Volatile.Write(ref state,0);}
    }
    public void Dispose()
    {
        int previous=Interlocked.CompareExchange(ref state,2,0);if(previous==2)return;if(previous==1)throw new InvalidOperationException("Wait for the active evaluation before disposal.");
        arena=null;scratch=null;plan=null;
    }
}
