using CtxDrop.BackgroundRemoval.Managed;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace CtxDrop.BackgroundRemoval.Tests;
internal static class Fixtures
{
    internal static TensorSpec Image(string name,int c,int h,int w,int offset=0)=>new(name,[1,c,h,w]){Offset=offset};
    internal static NodeData Node(string op,string[] inputs,string output,params AttributeData[] attrs)=>new(op,inputs,[output],attrs.ToDictionary(x=>x.Name));
    internal static AttributeData Integer(string name,long value)=>new(name,2,value,null,null,null,null);
    internal static AttributeData Integers(string name,params long[] values)=>new(name,7,null,null,null,null,values);
    internal static ModelData MeanModel()=>new(8,13,[Node("ReduceMean",["input"],"mask",Integers("axes",1),Integer("keepdims",1))],[],[new("input",1,[1,3,320,320])],[new("mask",1,[1,1,320,320])]);
    internal static byte[] Join(params byte[][] arrays)=>arrays.SelectMany(x=>x).ToArray();
    internal static byte[] V(ulong value){var bytes=new List<byte>();do{byte b=(byte)(value&127);value>>=7;bytes.Add((byte)(b|(value>0?128:0)));}while(value>0);return bytes.ToArray();}
    internal static byte[] N(int field,ulong value)=>Join(V((ulong)field<<3),V(value));
    internal static byte[] B(int field,params byte[][] payload){byte[] data=Join(payload);return Join(V(((ulong)field<<3)|2),V((ulong)data.Length),data);}
    internal static byte[] S(int field,string value)=>B(field,Encoding.UTF8.GetBytes(value));
    internal static byte[] Value(string name,int channels=3)=>Join(S(1,name),B(2,B(1,N(1,1),B(2,B(1,N(1,1)),B(1,N(1,(ulong)channels)),B(1,N(1,320)),B(1,N(1,320))))));
    internal static byte[] Envelope(byte[] graph)=>Join(N(1,8),B(7,graph),B(8,N(2,13)));
    internal static byte[] MeanBytes()=>Envelope(Join(B(1,S(1,"input"),S(2,"mask"),S(4,"ReduceMean"),B(5,S(1,"axes"),N(20,7),N(8,1)),B(5,S(1,"keepdims"),N(20,2),N(3,1))),B(11,Value("input")),B(12,Value("mask",1))));
}
public sealed class ParserTests
{
    [Fact]
    public void Original_profile_parses_compiles_and_evaluates_analytic_channel_mean()
    {
        var plan=ModelCompiler.Compile(OnnxReader.Read(Fixtures.MeanBytes()));Assert.Equal("ReduceMean",Assert.Single(plan.Nodes).Node.Op);
        string path=Path.Combine(CtxDrop.Core.AppPaths.TempDir,"ctxdrop-owned-mean-"+Guid.NewGuid().ToString("N")+".onnx");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,Fixtures.MeanBytes());using var session=ManagedMaskModel.Load(path);var input=new float[3*320*320];
            for(int p=0;p<320*320;p++){input[p]=p%7;input[320*320+p]=p%11;input[2*320*320+p]=p%13;}
            var result=session.Evaluate(input);for(int p=0;p<result.Length;p++)Assert.Equal((input[p]+input[320*320+p]+input[2*320*320+p])/3,result[p]);
            using var canceled=new CancellationTokenSource();canceled.Cancel();Assert.Throws<OperationCanceledException>(()=>session.Evaluate(input,canceled.Token));Assert.Equal(result,session.Evaluate(input));
            Assert.Throws<InvalidDataException>(()=>ManagedMaskModel.Load(path,default,new string('0',64)));
            session.Dispose();Assert.Equal(0,session.OwnedNumericalBytes);Assert.Throws<InvalidOperationException>(()=>session.Evaluate(input));
        }
        finally{File.Delete(path);}
    }
    public static IEnumerable<object[]> Malformed()
    {
        yield return [Fixtures.Join(Fixtures.V((1UL<<30)<<3),new byte[]{0})];yield return [new byte[]{8,128}];yield return [new byte[]{8,255,255,255,255,255,255,255,255,255,2}];yield return [new byte[]{58,255,255,255,255,127}];yield return [new byte[]{0}];yield return [new byte[]{11}];
        yield return [Fixtures.Envelope(Fixtures.B(1,Fixtures.S(4,"Relu"),Fixtures.S(2,"a"),Fixtures.B(5,Fixtures.S(1,"x"),Fixtures.N(20,2),Fixtures.N(3,1),Fixtures.B(14,[]))))];
        yield return [Fixtures.Envelope(Fixtures.B(5,Fixtures.S(8,"nan"),Fixtures.N(2,1),Fixtures.N(1,1),Fixtures.B(9,new byte[]{0,0,192,127})))];
        yield return [Fixtures.Envelope(Fixtures.B(1,Fixtures.S(4,new string('x',4097)),Fixtures.S(2,"output")))];
        yield return [Fixtures.Envelope(Fixtures.B(1,Fixtures.B(4,new byte[]{255}),Fixtures.S(2,"output")))];
        yield return [Fixtures.Join(Fixtures.N(1,8),Fixtures.N(1,8))];
        yield return [Fixtures.Join(Fixtures.N(1,8),Fixtures.B(25,[]))];
        yield return [Fixtures.Envelope(Fixtures.B(5,Fixtures.S(8,"external"),Fixtures.N(2,1),Fixtures.B(13,[])))];
        yield return [Fixtures.Envelope(Fixtures.B(5,Fixtures.S(8,"tooBig"),Fixtures.N(2,1),Fixtures.N(1,int.MaxValue)))];
        yield return [Fixtures.Envelope(Fixtures.B(5,Fixtures.S(8,"badPayload"),Fixtures.N(2,1),Fixtures.N(1,1),Fixtures.B(9,new byte[3])))];
        yield return [Fixtures.Envelope(Fixtures.B(1,Fixtures.S(4,"Relu"),Fixtures.S(2,"a"),Fixtures.S(7,"custom")))];
        yield return [Fixtures.Envelope(Fixtures.B(1,Fixtures.S(4,"Relu"),Fixtures.S(2,"a"),Fixtures.B(5,Fixtures.S(1,"x"),Fixtures.S(1,"x"))))];
    }
    [Theory,MemberData(nameof(Malformed))]
    public void Malformed_messages_fail_without_large_allocations(byte[] bytes)
    {
        long before=GC.GetAllocatedBytesForCurrentThread();Assert.ThrowsAny<Exception>(()=>OnnxReader.Read(bytes));Assert.True(GC.GetAllocatedBytesForCurrentThread()-before<2*1024*1024);
    }
    [Fact]
    public void Repeated_scalar_float_fields_are_linear_and_cumulatively_bounded()
    {
        const int count=100000;var payload=new byte[count*5];for(int i=0;i<count;i++){payload[i*5]=37;BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(i*5+1),.25f);}
        byte[] tensor=Fixtures.Join(Fixtures.N(1,count),Fixtures.N(2,1),Fixtures.S(8,"weight"),payload);
        byte[] bytes=Fixtures.Envelope(Fixtures.B(5,tensor));long before=GC.GetAllocatedBytesForCurrentThread();var clock=Stopwatch.StartNew();
        Assert.Equal(count,Assert.Single(OnnxReader.Read(bytes).Weights).Floats!.Length);Assert.True(clock.Elapsed<TimeSpan.FromSeconds(3));Assert.True(GC.GetAllocatedBytesForCurrentThread()-before<16*1024*1024);
    }
    [Fact]
    public void Node_limit_duplicate_producers_cycles_missing_inputs_and_unknown_attributes_fail()
    {
        var mean=Fixtures.MeanModel();
        Assert.Throws<InvalidDataException>(()=>OnnxReader.Read(Fixtures.Envelope(Fixtures.Join(Enumerable.Repeat(Fixtures.B(1,Fixtures.S(4,"Relu"),Fixtures.S(2,"x")),2049).ToArray()))));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Nodes=[mean.Nodes[0],mean.Nodes[0]]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Ir=6,Opset=11,Nodes=[Fixtures.Node("Relu",["b"],"a"),Fixtures.Node("Relu",["a"],"b")]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Nodes=[mean.Nodes[0] with{Inputs=["missing"]}]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Nodes=[Fixtures.Node("ReduceMean",["input"],"mask",Fixtures.Integer("unsupported",1))]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Inputs=[new("input",1,[1,3,0,320])]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Outputs=[new("mask",7,[1,1,320,320])]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Outputs=[new("mask",1,[1,2,320,320])]}));
        Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(mean with{Outputs=[mean.Outputs[0],new("missing",1,[0,0,0,0])]}));
    }
    [Fact]
    public void Metadata_operators_fold_constants_negative_gather_and_slice_without_runtime_buffers()
    {
        TensorSpec Infer(NodeData node,params TensorSpec[] inputs)=>ModelCompiler.Infer(node,inputs,11,out _);
        var shape=Infer(Fixtures.Node("Shape",["input"],"shape"),Fixtures.Image("input",3,12,19));Assert.Equal(new long[]{1,3,12,19},shape.Metadata);
        var gather=Infer(Fixtures.Node("Gather",["shape","index"],"height",Fixtures.Integer("axis",0)),shape,new("index",[],metadata:[-2]));Assert.Equal(new long[]{12},gather.Metadata);Assert.Empty(gather.Shape);
        var vector=Infer(Fixtures.Node("Unsqueeze",["height"],"vector",Fixtures.Integers("axes",0)),gather);Assert.Equal(new[]{1},vector.Shape);
        var cast=Infer(Fixtures.Node("Cast",["vector"],"cast",Fixtures.Integer("to",7)),vector);Assert.Equal(vector.Metadata,cast.Metadata);
        var sliced=Infer(Fixtures.Node("Slice",["shape","start","end","axis","step"],"slice"),shape,new("start",[1],metadata:[-3]),new("end",[1],metadata:[long.MaxValue]),new("axis",[1],metadata:[0]),new("step",[1],metadata:[1]));Assert.Equal(new long[]{3,12,19},sliced.Metadata);
        var concat=Infer(Fixtures.Node("Concat",["vector","slice"],"combined",Fixtures.Integer("axis",0)),vector,sliced);Assert.Equal(new long[]{12,3,12,19},concat.Metadata);
        var tensor=new TensorData("",7,[],null,[-1]);var constant=Infer(Fixtures.Node("Constant",[],"constant",new AttributeData("value",4,null,null,null,tensor,null)));Assert.Equal(new long[]{-1},constant.Metadata);
        Assert.Throws<InvalidDataException>(()=>Infer(Fixtures.Node("Gather",["shape","index"],"bad"),shape,new("index",[],metadata:[-5])));
        Assert.Throws<InvalidDataException>(()=>Infer(Fixtures.Node("Slice",["shape","start","end","axis","step"],"bad"),shape,new("start",[1],metadata:[0]),new("end",[1],metadata:[4]),new("axis",[1],metadata:[0]),new("step",[1],metadata:[2])));
    }
    [Fact]
    public void Global_descriptor_budget_refuses_many_attributes_before_large_dictionary_growth()
    {
        byte[] node(int index)=>Fixtures.B(1,Fixtures.S(4,"Relu"),Fixtures.S(2,"out"+index),Fixtures.Join(Enumerable.Range(0,32).Select(a=>Fixtures.B(5,Fixtures.S(1,"attribute"+a),Fixtures.N(20,2),Fixtures.N(3,1))).ToArray()));
        byte[] message=Fixtures.Envelope(Fixtures.Join(Enumerable.Range(0,400).Select(node).ToArray()));long before=GC.GetAllocatedBytesForCurrentThread();
        var error=Assert.Throws<InvalidDataException>(()=>OnnxReader.Read(message));Assert.Contains("budget",error.Message);Assert.True(GC.GetAllocatedBytesForCurrentThread()-before<16*1024*1024);
    }    [Fact]
    public void Precommit_cancellation_and_existing_output_never_change_the_destination()
    {
        string root=Path.Combine(CtxDrop.Core.AppPaths.TempDir,"commit-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            string source=Path.Combine(root,"rendered.png"),output=Path.Combine(root,"output.png");File.WriteAllText(source,"rendered");
            using var cancellation=new CancellationTokenSource();cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(()=>CtxDrop.BackgroundRemoval.Program.CommitOutput(source,output,cancellation.Token));Assert.False(File.Exists(output));Assert.Equal("rendered",File.ReadAllText(source));
            File.WriteAllText(output,"existing");Assert.Throws<IOException>(()=>CtxDrop.BackgroundRemoval.Program.CommitOutput(source,output,default));Assert.Equal("existing",File.ReadAllText(output));Assert.Equal("rendered",File.ReadAllText(source));
        }
        finally{Directory.Delete(root,true);}
    }    [Fact]
    public void Seeded_malformed_protobuf_never_escapes_its_declared_error_boundary()
    {
        var random=new Random(89317);for(int i=0;i<1000;i++)
        {
            var bytes=new byte[random.Next(1,1024)];random.NextBytes(bytes);
            try{OnnxReader.Read(bytes);}
            catch(Exception ex)when(ex is InvalidDataException or OverflowException or DecoderFallbackException){continue;}
            throw new Exception("Random bytes unexpectedly formed a supported model.");
        }
    }
    [Fact]
    public void Excess_arena_and_convolution_work_are_refused_before_arena_allocation()
    {
        AttributeData[] attrs=[Fixtures.Integers("kernel_shape",3,3),Fixtures.Integers("pads",1,1,1,1)];
        TensorData Weight(string name,int output,int input)=>new(name,1,[output,input,3,3],new float[output*input*9],null);
        TensorData Bias(string name,int channels)=>new(name,1,[channels],new float[channels],null);
        var input=new ValueData("input",1,[1,3,320,320]);var output=new ValueData("mask",1,[1,1,320,320]);
        var stem=Fixtures.Node("Conv",["input","stemW","stemB"],"stem",attrs);
        var weights=new[]{Weight("stemW",128,3),Bias("stemB",128),Weight("endW",1,128),Bias("endB",1)};
        var nodes=new[]{stem,Fixtures.Node("Relu",["stem"],"r1"),Fixtures.Node("Relu",["stem"],"r2"),Fixtures.Node("Relu",["stem"],"r3"),Fixtures.Node("Add",["r1","r2"],"sum"),Fixtures.Node("Add",["sum","r3"],"all"),Fixtures.Node("Conv",["all","endW","endB"],"mask",attrs)};
        var model=new ModelData(6,11,nodes,weights,[input],[output]);var error=Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(model));Assert.Contains("memory budget",error.Message);
        var heavy=Weight("heavyW",128,128);var heavyNodes=new[]{stem,Fixtures.Node("Conv",["stem","heavyW","stemB"],"h1",attrs),Fixtures.Node("Conv",["h1","heavyW","stemB"],"h2",attrs),Fixtures.Node("Conv",["h2","heavyW","stemB"],"h3",attrs),Fixtures.Node("Conv",["h3","endW","endB"],"mask",attrs)};
        error=Assert.Throws<InvalidDataException>(()=>ModelCompiler.Compile(model with{Nodes=heavyNodes,Weights=[..weights,heavy]}));Assert.Contains("work limit",error.Message);
    }    [Fact]
    public void Arena_reuses_coalesced_blocks_and_preserves_live_intervals()
    {
        var allocator=new ModelCompiler.ArenaPlanner();int a=allocator.Allocate(17),b=allocator.Allocate(16),c=allocator.Allocate(8);Assert.Equal(64,allocator.HighWater);
        allocator.Free(a,17);allocator.Free(b,16);Assert.Equal(a,allocator.Allocate(40));Assert.Equal(48,c);Assert.Equal(64,allocator.HighWater);
        var plan=ModelCompiler.Compile(Fixtures.MeanModel());Assert.True(plan.Input.Offset+plan.Input.Elements<=plan.Output.Offset);
    }
}
public sealed class KernelTests
{
    [Fact]
    public void Scalar_convolution_agrees_with_hand_computed_cross_correlation()
    {
        var output=new float[9];TensorKernels.ConvScalar([1,2,3,4,5,6,7,8,9],0,output,0,Enumerable.Repeat(1f,9).ToArray(),[0],1,3,3,1,3,1,default);
        Assert.Equal(new float[]{12,21,16,27,45,33,24,39,28},output);
        TensorKernels.ConvScalar([2,-3],0,output,0,[3,4],[1],2,1,1,1,1,1,default);Assert.Equal(-5,output[0]);
    }
    [Theory]
    [InlineData(1,1,1,1,1)] [InlineData(3,1,2,3,5)] [InlineData(3,2,3,7,19)] [InlineData(3,4,2,3,23)] [InlineData(3,8,1,9,17)]
    public void Simd_tiled_convolution_matches_scalar_with_bias_padding_dilation_and_vector_tails(int kernel,int dilation,int channels,int height,int width)
    {
        const int outputs=5;int size=channels*height*width,outputSize=outputs*height*width;var arena=new float[size+outputSize+32];
        var random=new Random(145);for(int i=0;i<size;i++)arena[i]=(float)(random.NextDouble()*2-1);
        var weights=Enumerable.Range(0,outputs*channels*kernel*kernel).Select(_=>(float)(random.NextDouble()-.5)).ToArray();float[] bias=[.1f,-.2f,.3f,-.4f,.5f];
        var input=Fixtures.Image("input",channels,height,width);var weight=new TensorSpec("weight",[outputs,channels,kernel,kernel],weights);var biases=new TensorSpec("bias",[outputs],bias);var output=Fixtures.Image("out",outputs,height,width,size+16);
        var node=new PlannedNode(Fixtures.Node("Conv",["input","weight","bias"],"out"),[input,weight,biases],output,dilation);var expected=new float[outputSize];
        TensorKernels.ConvScalar(arena,0,expected,0,weights,bias,channels,height,width,outputs,kernel,dilation,default);
        TensorKernels.Conv(arena,node,[new float[TensorKernels.MaximumK*TensorKernels.Tile],new float[TensorKernels.MaximumK*TensorKernels.Tile]],default);
        Assert.Equal(expected,arena.Skip(output.Offset).Take(outputSize).ToArray());
    }
    [Fact]
    public void Odd_pooling_excludes_missing_pixels_for_negative_inputs()
    {
        var input=Fixtures.Image("in",1,3,5);var output=Fixtures.Image("out",1,2,3,16);var arena=new float[22];for(int i=0;i<15;i++)arena[i]=-i-1;
        TensorKernels.Pool(arena,new(Fixtures.Node("MaxPool",["in"],"out"),[input],output),default);Assert.Equal(new float[]{-1,-3,-5,-11,-13,-15},arena.Skip(16));
    }
    [Theory][InlineData(1,1)][InlineData(3,5)][InlineData(5,2)]
    public void Resize_obeys_half_pixel_coordinates_non_square_borders_and_length_one(int oh,int ow)
    {
        var input=Fixtures.Image("in",1,2,3);var output=Fixtures.Image("out",1,oh,ow,8);var arena=new float[8+oh*ow];new float[]{0,1,2,10,11,12}.CopyTo(arena,0);
        TensorKernels.Resize(arena,new(Fixtures.Node("Resize",["in"],"out"),[input],output),default);
        for(int y=0;y<oh;y++)for(int x=0;x<ow;x++)
        {double fy=oh==1?0:Math.Clamp((y+.5)/(oh/2.0)-.5,0,1),fx=ow==1?0:Math.Clamp((x+.5)/(ow/3.0)-.5,0,2);Assert.InRange(Math.Abs(arena[8+y*ow+x]-(10*fy+fx)),0,2e-6);}
    }
    [Fact]
    public void Elementwise_concat_and_mean_preserve_order_and_sigmoid_extremes()
    {
        float[] arena=[-1000,-1,0,1,1000,0,0,0,0,0,0,0,0,0,0,0];var input=Fixtures.Image("in",1,1,5);var output=Fixtures.Image("out",1,1,5,5);
        TensorKernels.Elementwise(arena,new(Fixtures.Node("Sigmoid",["in"],"out"),[input],output),default);
        Assert.Equal(0,arena[5]);Assert.Equal(.5f,arena[7]);Assert.Equal(1,arena[9]);Assert.InRange(arena[6],.26894f,.26895f);
        TensorKernels.Elementwise(arena,new(Fixtures.Node("Relu",["in"],"out"),[input],output),default);Assert.Equal(new float[]{0,0,0,1,1000},arena.Skip(5).Take(5));
        TensorKernels.Elementwise(arena,new(Fixtures.Node("Add",["in","out"],"sum"),[input,output],Fixtures.Image("sum",1,1,5,10)),default);Assert.Equal(new float[]{-1000,-1,0,2,2000},arena.Skip(10).Take(5));
        float[] concatenated=new float[8];new float[]{1,2,3,4}.CopyTo(concatenated,0);var a=Fixtures.Image("a",1,1,2);var b=Fixtures.Image("b",1,1,2,2);var target=Fixtures.Image("c",2,1,2,4);
        TensorKernels.Concat(concatenated,new(Fixtures.Node("Concat",["a","b"],"c"),[a,b],target),default);Assert.Equal(new float[]{1,2,3,4},concatenated.Skip(4));
    }
}
