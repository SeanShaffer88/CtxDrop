namespace CtxDrop.BackgroundRemoval.Managed;

internal sealed class TensorSpec(string name,int[] shape,float[]? constant=null,long[]? metadata=null)
{
    public string Name{get;}=name;public int[] Shape{get;}=shape;public float[]? Constant{get;}=constant;public long[]? Metadata{get;}=metadata;
    public int Offset{get;set;}=-1;
    public int Elements{get;}=Product(shape);
    public bool Dynamic=>Constant is null&&Metadata is null;
    internal static int Product(int[] shape){long n=1;foreach(int d in shape){n=checked(n*d);if(d<0||n>16*1024*1024)throw OnnxReader.Bad("Tensor size limit.");}return (int)n;}
}
internal sealed record PlannedNode(NodeData Node,TensorSpec[] Inputs,TensorSpec Output,int Dilation=1);
internal sealed record CompiledPlan(TensorSpec Input,TensorSpec Output,PlannedNode[] Nodes,int ArenaElements,long WeightBytes,long ConvolutionFlops);

internal static class ModelCompiler
{
    static readonly HashSet<string> Operators=["Conv","Relu","MaxPool","Concat","Shape","Constant","Gather","Unsqueeze","Slice","Cast","Resize","Add","Sigmoid","ReduceMean"];
    public static CompiledPlan Compile(ModelData model,CancellationToken ct=default)
    {
        if(model.Nodes.Length==0||model.Outputs.Length==0)throw Bad("Empty graph.");
        if(model.Opset==13&&(model.Nodes.Length!=1||model.Nodes[0].Op!="ReduceMean"))throw Bad("Only the original ReduceMean fixture uses opset13.");
        var tensors=new Dictionary<string,TensorSpec>(StringComparer.Ordinal);long weights=0;
        foreach(var weight in model.Weights)
        {
            if(weight.Name.Length==0||!tensors.TryAdd(weight.Name,new(weight.Name,weight.Shape,weight.Floats,weight.Integers)))throw Bad("Duplicate initializer.");
            weights=checked(weights+(weight.Floats?.LongLength*4??weight.Integers!.LongLength*8));
        }
        if(model.Inputs.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=model.Inputs.Length||model.Outputs.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=model.Outputs.Length)throw Bad("Duplicate graph value.");
        var inputs=model.Inputs.Where(x=>!tensors.ContainsKey(x.Name)).ToArray();
        if(inputs.Length!=1||inputs[0].Type!=1||!inputs[0].Shape.SequenceEqual(new[]{1,3,320,320}))throw Bad("Expected one fixed float32 image input.");
        var input=new TensorSpec(inputs[0].Name,inputs[0].Shape);tensors.Add(input.Name,input);
        var producers=new Dictionary<string,int>(StringComparer.Ordinal);var names=new HashSet<string>(tensors.Keys,StringComparer.Ordinal);
        for(int i=0;i<model.Nodes.Length;i++)
        {
            var node=model.Nodes[i];if(!Operators.Contains(node.Op)||node.Op=="ReduceMean"&&model.Opset!=13)throw Bad("Unsupported operator.");
            foreach(string output in node.Outputs){if(!names.Add(output)||!producers.TryAdd(output,i))throw Bad("Duplicate tensor producer.");}
            foreach(string edge in node.Inputs)if(edge.Length>0)names.Add(edge);
        }
        if(names.Count>8192)throw Bad("Tensor name limit.");
        var degree=new int[model.Nodes.Length];var dependents=Enumerable.Range(0,degree.Length).Select(_=>new List<int>()).ToArray();
        for(int i=0;i<model.Nodes.Length;i++)foreach(string edge in model.Nodes[i].Inputs.Where(x=>x.Length>0).Distinct(StringComparer.Ordinal))
        {
            if(producers.TryGetValue(edge,out int producer)){degree[i]++;dependents[producer].Add(i);}
            else if(!tensors.ContainsKey(edge))throw Bad("Missing tensor producer.");
        }
        var queue=new Queue<int>(Enumerable.Range(0,degree.Length).Where(i=>degree[i]==0));var order=new List<int>();
        while(queue.TryDequeue(out int index)){order.Add(index);foreach(int next in dependents[index])if(--degree[next]==0)queue.Enqueue(next);}
        if(order.Count!=model.Nodes.Length)throw Bad("Graph cycle.");
        var required=new HashSet<int>();var pending=new Stack<string>();pending.Push(model.Outputs[0].Name);
        while(pending.TryPop(out string? name))if(producers.TryGetValue(name,out int index)&&required.Add(index))foreach(string edge in model.Nodes[index].Inputs)if(edge.Length>0)pending.Push(edge);
        var plan=new List<PlannedNode>();long flops=0;
        foreach(int index in order)
        {
            ct.ThrowIfCancellationRequested();var node=model.Nodes[index];var args=node.Inputs.Select(x=>x.Length==0?new TensorSpec("",[0],[]):tensors[x]).ToArray();
            var output=Infer(node,args,model.Opset,out int dilation);if(!tensors.TryAdd(output.Name,output))throw Bad("Duplicate inferred tensor.");
            if(output.Constant is not null)weights=checked(weights+output.Constant.LongLength*4);
            if(weights>16*1024*1024)throw Bad("Weight byte limit.");
            if(required.Contains(index)&&output.Dynamic)
            {
                if(node.Op=="Conv")flops=checked(flops+2L*output.Elements*args[1].Elements/output.Shape[1]);
                if(flops>80_000_000_000)throw Bad("Convolution work limit.");
                plan.Add(new(node,args,output,dilation));
            }
        }
        if(!tensors.TryGetValue(model.Outputs[0].Name,out var final)||!final.Dynamic||!final.Shape.SequenceEqual(new[]{1,1,320,320}))throw Bad("First output must be a fixed float32 mask.");
        var declaration=model.Outputs[0];
        if(declaration.Type!=1||declaration.Shape.Length!=4||declaration.Shape.Where((dimension,index)=>dimension>0&&dimension!=final.Shape[index]).Any())throw Bad("First output declaration conflicts with the inferred float32 mask.");
        if(model.Outputs.Any(output=>!tensors.ContainsKey(output.Name)))throw Bad("A declared output has no producer.");
        var last=new Dictionary<TensorSpec,int>{{input,-1}};
        for(int i=0;i<plan.Count;i++){last.TryAdd(plan[i].Output,i);foreach(var tensor in plan[i].Inputs.Where(x=>x.Dynamic))last[tensor]=i;}
        last[final]=plan.Count;
        var allocator=new ArenaPlanner();input.Offset=allocator.Allocate(input.Elements);
        var live=new HashSet<TensorSpec>{input};
        for(int i=0;i<plan.Count;i++)
        {
            var output=plan[i].Output;output.Offset=allocator.Allocate(output.Elements);
            foreach(var active in live)if(output.Offset<active.Offset+active.Elements&&active.Offset<output.Offset+output.Elements)throw Bad("Overlapping live arena ranges.");
            live.Add(output);
            foreach(var tensor in live.Where(t=>last[t]==i).ToArray()){allocator.Free(tensor.Offset,tensor.Elements);live.Remove(tensor);}
        }
        if(allocator.HighWater>160*1024*1024/4||allocator.HighWater*4L+weights+16*1024*1024+4*1024*1024+8*1024*1024+32*1024*1024>240L*1024*1024)throw Bad("Engine memory budget.");
        return new(input,final,plan.ToArray(),allocator.HighWater,weights,flops);
    }
    internal static TensorSpec Infer(NodeData n,TensorSpec[] a,long opset,out int dilation)
    {
        dilation=1;string name=n.Outputs[0];var attributes=n.Attributes;
        void Arity(int min,int max){if(a.Length<min||a.Length>max)throw Bad("Unsupported input arity.");}
        void Allow(params string[] allowed){if(attributes.Keys.Any(x=>!allowed.Contains(x,StringComparer.Ordinal)))throw Bad("Unsupported attribute.");}
        long I(string key,long fallback=0)=>attributes.TryGetValue(key,out var value)&&value.Type==2?value.Integer!.Value:attributes.ContainsKey(key)?throw Bad("Expected integer attribute."):fallback;
        long[] Is(string key,long[] fallback)=>attributes.TryGetValue(key,out var value)&&value.Type==7?value.Integers!:attributes.ContainsKey(key)?throw Bad("Expected integer list."):fallback;
        string S(string key,string fallback)=>attributes.TryGetValue(key,out var value)&&value.Type==3?value.Text!:attributes.ContainsKey(key)?throw Bad("Expected string attribute."):fallback;
        float F(string key,float fallback)=>attributes.TryGetValue(key,out var value)&&value.Type==1?value.Float!.Value:attributes.ContainsKey(key)?throw Bad("Expected float attribute."):fallback;
        void Image(TensorSpec value){if(!value.Dynamic||value.Shape.Length!=4||value.Shape[0]!=1||value.Shape[1] is <1 or >128||value.Shape[2] is <1 or >320||value.Shape[3] is <1 or >320)throw Bad("Unsupported image tensor shape.");}
        long[] Meta(int index)=>index<a.Length&&a[index].Metadata is not null?a[index].Metadata!:throw Bad("Data-dependent metadata is unsupported.");
        switch(n.Op)
        {
            case "Constant":
                Arity(0,0);Allow("value");if(!attributes.TryGetValue("value",out var v)||v.Type!=4)throw Bad("Expected tensor constant.");return new(name,v.Tensor!.Shape,v.Tensor.Floats,v.Tensor.Integers);
            case "Shape":Arity(1,1);Allow();return new(name,[a[0].Shape.Length],metadata:a[0].Shape.Select(x=>(long)x).ToArray());
            case "Gather":
                Arity(2,2);Allow("axis");if(I("axis")!=0||a[0].Shape.Length!=1||a[1].Shape.Length>1)throw Bad("Unsupported Gather.");var source=Meta(0);var indexes=Meta(1);var gathered=new long[indexes.Length];
                for(int i=0;i<indexes.Length;i++){long k=indexes[i]<0?indexes[i]+source.Length:indexes[i];if(k<0||k>=source.Length)throw Bad("Gather index out of range.");gathered[i]=source[k];}return new(name,a[1].Shape,metadata:gathered);
            case "Unsqueeze":Arity(1,1);Allow("axes");if(!Is("axes",[]).SequenceEqual(new long[]{0})||a[0].Shape.Length!=0)throw Bad("Unsupported Unsqueeze.");return new(name,[1],metadata:Meta(0));
            case "Cast":Arity(1,1);Allow("to");if(I("to")!=7)throw Bad("Unsupported Cast.");return new(name,a[0].Shape,metadata:Meta(0));
            case "Slice":
                Arity(3,5);Allow();if(a[0].Shape.Length!=1||Meta(1).Length!=1||Meta(2).Length!=1||a.Length>=4&&!Meta(3).SequenceEqual(new long[]{0})||a.Length==5&&!Meta(4).SequenceEqual(new long[]{1}))throw Bad("Unsupported Slice.");
                var data=Meta(0);long Clamp(long x)=>x<0?Math.Clamp(x+data.Length,0,data.Length):Math.Clamp(x,0,data.Length);
                int start=(int)Clamp(Meta(1)[0]),end=(int)Clamp(Meta(2)[0]);var sliced=data.Skip(start).Take(Math.Max(0,end-start)).ToArray();return new(name,[sliced.Length],metadata:sliced);
            case "Concat":
                Arity(1,16);Allow("axis");if(a.All(x=>x.Metadata is not null))
                {if(I("axis")!=0||a.Any(x=>x.Shape.Length!=1))throw Bad("Unsupported metadata concat.");var meta=a.SelectMany(x=>x.Metadata!).ToArray();if(meta.Length>64)throw Bad("Metadata vector limit.");return new(name,[meta.Length],metadata:meta);}
                foreach(var image in a)Image(image);if(I("axis")!=1||a.Any(x=>x.Shape[2]!=a[0].Shape[2]||x.Shape[3]!=a[0].Shape[3]))throw Bad("Unsupported image concat.");int channels=a.Sum(x=>x.Shape[1]);if(channels>128)throw Bad("Channel limit.");return new(name,[1,channels,a[0].Shape[2],a[0].Shape[3]]);
            case "Conv":
                Arity(3,3);Allow("dilations","group","kernel_shape","pads","strides","auto_pad");Image(a[0]);
                if(a[1].Constant is null||a[2].Constant is null||a[1].Shape.Length!=4||a[2].Shape.Length!=1)throw Bad("Convolution parameters must be fixed float32 tensors.");
                var shape=a[1].Shape;var dil=Is("dilations",[1,1]);int kernel=shape[2];
                if(dil.Length!=2||dil[0]!=dil[1]||dil[0] is not(1 or 2 or 4 or 8)||I("group",1)!=1||!Is("strides",[1,1]).SequenceEqual(new long[]{1,1})||S("auto_pad","NOTSET")!="NOTSET"||!Is("kernel_shape",[kernel,kernel]).SequenceEqual(new long[]{kernel,kernel})||kernel is not(1 or 3)||shape[3]!=kernel||shape[1]!=a[0].Shape[1]||shape[0] is <1 or >128||a[2].Elements!=shape[0])throw Bad("Unsupported convolution.");
                dilation=(int)dil[0];int pad=kernel==3?dilation:0;if(kernel==1&&dilation!=1||!Is("pads",[0,0,0,0]).SequenceEqual(new long[]{pad,pad,pad,pad}))throw Bad("Unsupported convolution padding.");return new(name,[1,shape[0],a[0].Shape[2],a[0].Shape[3]]);
            case "MaxPool":
                Arity(1,1);Allow("ceil_mode","kernel_shape","pads","strides","dilations","storage_order","auto_pad");Image(a[0]);
                if(I("ceil_mode")!=1||!Is("kernel_shape",[]).SequenceEqual(new long[]{2,2})||!Is("strides",[1,1]).SequenceEqual(new long[]{2,2})||!Is("pads",[0,0,0,0]).SequenceEqual(new long[]{0,0,0,0})||!Is("dilations",[1,1]).SequenceEqual(new long[]{1,1})||I("storage_order")!=0||S("auto_pad","NOTSET")!="NOTSET")throw Bad("Unsupported pooling.");return new(name,[1,a[0].Shape[1],(a[0].Shape[2]+1)/2,(a[0].Shape[3]+1)/2]);
            case "Resize":
                Arity(4,4);Allow("coordinate_transformation_mode","cubic_coeff_a","mode","nearest_mode","exclude_outside","extrapolation_value");Image(a[0]);var sizes=Meta(3);
                if(a[1].Constant?.Length!=0||a[2].Constant?.Length!=0||sizes.Length!=4||sizes[0]!=1||sizes[1]!=a[0].Shape[1]||sizes[2] is <1 or >320||sizes[3] is <1 or >320||S("mode","nearest")!="linear"||S("coordinate_transformation_mode","half_pixel")!="pytorch_half_pixel"||S("nearest_mode","round_prefer_floor")!="floor"||F("cubic_coeff_a",-.75f)!=-.75f||I("exclude_outside")!=0||F("extrapolation_value",0)!=0)throw Bad("Unsupported Resize.");return new(name,sizes.Select(x=>(int)x).ToArray());
            case "ReduceMean":Arity(1,1);Allow("axes","keepdims");Image(a[0]);if(opset!=13||!Is("axes",[]).SequenceEqual(new long[]{1})||I("keepdims",1)!=1)throw Bad("Unsupported ReduceMean.");return new(name,[1,1,a[0].Shape[2],a[0].Shape[3]]);
            case "Add":Arity(2,2);Allow();Image(a[0]);Image(a[1]);if(!a[0].Shape.SequenceEqual(a[1].Shape))throw Bad("Broadcast Add is unsupported.");return new(name,a[0].Shape);
            case "Relu":case "Sigmoid":Arity(1,1);Allow();Image(a[0]);return new(name,a[0].Shape);
            default:throw Bad("Unsupported operator.");
        }
    }
    static InvalidDataException Bad(string message)=>OnnxReader.Bad(message);
    internal sealed class ArenaPlanner
    {
        readonly List<(int Offset,int Length)> free=[];public int HighWater{get;private set;}
        static int Align(int n)=>checked((n+15)/16*16);
        public int Allocate(int elements)
        {
            int n=Align(elements);for(int i=0;i<free.Count;i++)if(free[i].Length>=n)
            {var block=free[i];if(block.Length==n)free.RemoveAt(i);else free[i]=(block.Offset+n,block.Length-n);return block.Offset;}
            int offset=HighWater;HighWater=checked(HighWater+n);return offset;
        }
        public void Free(int offset,int elements)
        {
            free.Add((offset,Align(elements)));free.Sort((a,b)=>a.Offset.CompareTo(b.Offset));
            for(int i=0;i+1<free.Count;)if(free[i].Offset+free[i].Length==free[i+1].Offset){free[i]=(free[i].Offset,free[i].Length+free[i+1].Length);free.RemoveAt(i+1);}else i++;
        }
    }
}
