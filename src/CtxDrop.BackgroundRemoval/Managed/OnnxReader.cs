using System.Buffers.Binary;
using System.Text;

namespace CtxDrop.BackgroundRemoval.Managed;

// Original bounded reader for the ONNX v1.16 schema. It does not resolve external data.
internal sealed record TensorData(string Name,int Type,int[] Shape,float[]? Floats,long[]? Integers);
internal sealed record AttributeData(string Name,int Type,long? Integer,float? Float,string? Text,TensorData? Tensor,long[]? Integers);
internal sealed record NodeData(string Op,string[] Inputs,string[] Outputs,Dictionary<string,AttributeData> Attributes);
internal sealed record ValueData(string Name,int Type,int[] Shape);
internal sealed record ModelData(long Ir,long Opset,NodeData[] Nodes,TensorData[] Weights,ValueData[] Inputs,ValueData[] Outputs);

internal static class OnnxReader
{
    internal const int MaximumBytes=16*1024*1024;
    internal static ModelData Read(byte[] bytes,CancellationToken ct=default)
    {
        if(bytes.Length is <1 or >MaximumBytes)throw Bad("Model byte limit.");
        var budget=new Budget(ct);var r=new Reader(bytes,budget);long ir=0,opset=0;ModelData? graph=null;bool hasOpset=false;
        var seen=new HashSet<int>();
        while(r.Next(out int f,out int w))
        {
            if(f is 1 or 7)Unique(seen,f);
            switch(f)
            {
                case 1:ir=(long)r.Number(w);break;
                case 7:graph=Graph(r.Child(w));break;
                case 8:
                    if(hasOpset)throw Bad("Multiple operator domains.");hasOpset=true;
                    var op=r.Child(w);string domain="";var opSeen=new HashSet<int>();
                    while(op.Next(out int of,out int ow)){if(of is 1 or 2)Unique(opSeen,of);if(of==1)domain=op.Text(ow);else if(of==2)opset=(long)op.Number(ow);else op.Skip(ow);}
                    if(domain!="")throw Bad("Custom operator domain.");break;
                case 20:case 25:throw Bad("Training or local functions are unsupported.");
                default:r.Skip(w);break;
            }
        }
        if(graph is null||!hasOpset||!(ir==6&&opset==11||ir==8&&opset==13))throw Bad("Unsupported ONNX profile.");
        return graph with{Ir=ir,Opset=opset};
    }
    static ModelData Graph(Reader r)
    {
        r.Budget.Descriptor(256);
        var nodes=new List<NodeData>();var weights=new List<TensorData>();var inputs=new List<ValueData>();var outputs=new List<ValueData>();
        while(r.Next(out int f,out int w))switch(f)
        {
            case 1:if(nodes.Count>=2048)throw Bad("Node limit.");nodes.Add(Node(r.Child(w)));break;
            case 5:if(weights.Count>=1024)throw Bad("Initializer limit.");weights.Add(Tensor(r.Child(w)));break;
            case 11:if(inputs.Count>=1024)throw Bad("Input limit.");inputs.Add(Value(r.Child(w)));break;
            case 12:if(outputs.Count>=16)throw Bad("Output limit.");outputs.Add(Value(r.Child(w)));break;
            case 15:throw Bad("Sparse tensors are unsupported.");
            default:r.Skip(w);break;
        }
        return new(0,0,nodes.ToArray(),weights.ToArray(),inputs.ToArray(),outputs.ToArray());
    }
    static NodeData Node(Reader r)
    {
        r.Budget.Descriptor(512);
        var inputs=new List<string>();var outputs=new List<string>();var attrs=new Dictionary<string,AttributeData>(StringComparer.Ordinal);string op="",domain="";var seen=new HashSet<int>();
        while(r.Next(out int f,out int w))switch(f)
        {
            case 1:if(inputs.Count>=16)throw Bad("Input edge limit.");inputs.Add(r.Text(w));break;
            case 2:if(outputs.Count>=16)throw Bad("Output edge limit.");outputs.Add(r.Text(w));break;
            case 3:r.Text(w);break;
            case 4:Unique(seen,f);op=r.Text(w);break;
            case 5:if(attrs.Count>=32)throw Bad("Attribute limit.");var a=Attribute(r.Child(w));if(!attrs.TryAdd(a.Name,a))throw Bad("Duplicate attribute.");break;
            case 7:Unique(seen,f);domain=r.Text(w);break;
            default:r.Skip(w);break;
        }
        if(domain!=""||op.Length==0||outputs.Count!=1||outputs[0].Length==0)throw Bad("Unsupported node domain or output arity.");
        return new(op,inputs.ToArray(),outputs.ToArray(),attrs);
    }
    static AttributeData Attribute(Reader r)
    {
        r.Budget.Descriptor(384);
        string name="";int type=0;long? integer=null;float? number=null;string? text=null;TensorData? tensor=null;long[]? integers=null;var seen=new HashSet<int>();
        while(r.Next(out int f,out int w))
        {
            if(f is 1 or 2 or 3 or 4 or 5 or 20)Unique(seen,f);
            switch(f)
            {
                case 1:name=r.Text(w);break;case 2:number=r.Single(w);break;case 3:integer=unchecked((long)r.Number(w));break;
                case 4:text=r.Text(w);break;case 5:tensor=Tensor(r.Child(w));break;
                case 8:integers=Append(integers,r.Longs(w),64);break;case 20:type=checked((int)r.Number(w));break;
                case 6:case 7:case 9:case 10:case 11:case 14:case 15:case 21:case 22:case 23:throw Bad("Unsupported attribute value.");
                default:r.Skip(w);break;
            }
        }
        int payloads=(integer.HasValue?1:0)+(number.HasValue?1:0)+(text is not null?1:0)+(tensor is not null?1:0)+(integers is not null?1:0);
        if(name.Length==0||payloads!=1||!(type==1&&number.HasValue||type==2&&integer.HasValue||type==3&&text is not null||type==4&&tensor is not null||type==7&&integers is not null))throw Bad("Attribute type conflict.");
        return new(name,type,integer,number,text,tensor,integers);
    }
    static TensorData Tensor(Reader r)
    {
        r.Budget.Descriptor(192);
        string name="";int type=0;long[]? dims=null,ints=null;float[]? floats=null;List<float>? floatValues=null;ReadOnlyMemory<byte>? raw=null;var seen=new HashSet<int>();
        while(r.Next(out int f,out int w))
        {
            if(f is 2 or 8 or 9)Unique(seen,f);
            switch(f)
            {
                case 1:dims=Append(dims,r.Longs(w),4);break;case 2:type=checked((int)r.Number(w));break;
                case 4:
                    var chunk=r.Singles(w);floatValues??=[];
                    if(chunk.Length>MaximumBytes/4-floatValues.Count)throw Bad("Repeated float payload limit.");
                    floatValues.AddRange(chunk);break;
                case 7:ints=Append(ints,r.Longs(w),64);break;case 8:name=r.Text(w);break;case 9:raw=r.Bytes(w);break;
                case 3:case 5:case 6:case 10:case 11:case 13:case 14:throw Bad("Unsupported tensor storage or external data.");
                default:r.Skip(w);break;
            }
        }
        floats=floatValues?.ToArray();
        if(type is not(1 or 7))throw Bad("Only float32 and int64 tensors are supported.");
        int[] shape=(dims??[]).Select(x=>x>=0&&x<=int.MaxValue?(int)x:throw Bad("Invalid tensor dimension.")).ToArray();
        long count=1;foreach(int d in shape){count=checked(count*d);if(count>MaximumBytes/4)throw Bad("Tensor element limit.");}
        if(type==7&&count>64)throw Bad("Metadata tensor limit.");
        int n=(int)count;
        if(raw.HasValue)
        {
            if(floats is not null||ints is not null||raw.Value.Length!=checked(n*(type==1?4:8)))throw Bad("Conflicting tensor payload or length.");
            r.Budget.ChargeData(raw.Value.Length);
            if(type==1){floats=new float[n];for(int i=0;i<n;i++)floats[i]=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(raw.Value.Span[(i*4)..]));}
            else {r.Budget.Descriptor(raw.Value.Length);ints=new long[n];for(int i=0;i<n;i++)ints[i]=BinaryPrimitives.ReadInt64LittleEndian(raw.Value.Span[(i*8)..]);}
        }
        else if(type==7)r.Budget.ChargeData(checked(n*8));
        if(type==1){floats??=[];if(ints is not null||floats.Length!=n||floats.Any(x=>!float.IsFinite(x)))throw Bad("Invalid float tensor.");}
        else {ints??=[];if(floats is not null||ints.Length!=n)throw Bad("Invalid int64 tensor.");}
        return new(name,type,shape,floats,ints);
    }
    static ValueData Value(Reader r)
    {
        r.Budget.Descriptor(192);
        string name="";int type=0;int[] shape=[];var seen=new HashSet<int>();
        while(r.Next(out int f,out int w))
        {
            if(f is 1 or 2)Unique(seen,f);
            if(f==1)name=r.Text(w);
            else if(f==2)
            {
                var t=r.Child(w);bool tensor=false;while(t.Next(out int tf,out int tw))
                {
                    if(tf!=1)throw Bad("Unsupported value type.");if(tensor)throw Bad("Duplicate value type.");tensor=true;
                    var a=t.Child(tw);var ts=new HashSet<int>();while(a.Next(out int af,out int aw))
                    {
                        if(af is 1 or 2)Unique(ts,af);if(af==1)type=checked((int)a.Number(aw));
                        else if(af==2)
                        {
                            var dims=a.Child(aw);var values=new List<int>();while(dims.Next(out int df,out int dw))
                            {
                                if(df!=1)throw Bad("Malformed shape.");if(values.Count>=4)throw Bad("Rank limit.");
                                var dim=dims.Child(dw);int value=0;var ds=new HashSet<int>();while(dim.Next(out int vf,out int vw)){if(vf is 1 or 2)Unique(ds,vf);if(vf==1)value=checked((int)dim.Number(vw));else if(vf==2){dim.Text(vw);value=0;}else dim.Skip(vw);}
                                values.Add(value);
                            }shape=values.ToArray();
                        }
                        else a.Skip(aw);
                    }
                }
            }
            else r.Skip(w);
        }
        if(name.Length==0)throw Bad("Unnamed value.");return new(name,type,shape);
    }
    static T[] Append<T>(T[]? current,T[] next,int cap){int n=checked((current?.Length??0)+next.Length);if(n>cap)throw Bad("Repeated field limit.");if(current is null)return next;var values=new T[n];current.CopyTo(values,0);next.CopyTo(values,current.Length);return values;}
    static void Unique(HashSet<int> fields,int f){if(!fields.Add(f))throw Bad("Duplicate singular field.");}
    internal static InvalidDataException Bad(string message)=>new(message);
    internal sealed class Budget(CancellationToken cancellation)
    {
        int fields,strings,data,descriptors;
        public void Descriptor(int n){descriptors=checked(descriptors+n);if(descriptors>4*1024*1024)throw Bad("Descriptor and metadata budget.");}
        public void Field(){cancellation.ThrowIfCancellationRequested();Descriptor(8);if(++fields>200000)throw Bad("Protobuf field limit.");}
        public void String(int n){strings=checked(strings+n);if(n>4096||strings>1024*1024)throw Bad("String limit.");Descriptor(checked(40+n*2));}
        public void ChargeData(int n){data=checked(data+n);if(data>MaximumBytes)throw Bad("Decoded tensor byte limit.");}
    }
    internal sealed class Reader(ReadOnlyMemory<byte> bytes,Budget budget,int depth=0)
    {
        int position;public Budget Budget=>budget;
        public bool Next(out int field,out int wire)
        {
            if(position==bytes.Length){field=wire=0;return false;}budget.Field();ulong tag=Varint();field=checked((int)(tag>>3));wire=(int)(tag&7);
            if(field is <1 or >536870911||wire is not(0 or 1 or 2 or 5))throw Bad("Invalid protobuf tag.");return true;
        }
        ulong Varint(){ulong value=0;for(int i=0;i<10;i++){if(position>=bytes.Length)throw Bad("Truncated varint.");byte b=bytes.Span[position++];if(i==9&&b>1)throw Bad("Overflowing varint.");value|=(ulong)(b&127)<<(7*i);if(b<128)return value;}throw Bad("Oversized varint.");}
        public ulong Number(int wire){if(wire!=0)throw Bad("Expected varint.");return Varint();}
        public ReadOnlyMemory<byte> Bytes(int wire){if(wire!=2)throw Bad("Expected bytes.");ulong length=Varint();if(length>(ulong)(bytes.Length-position))throw Bad("Truncated length.");var result=bytes.Slice(position,(int)length);position+=(int)length;return result;}
        public Reader Child(int wire){if(depth>=16)throw Bad("Message nesting limit.");budget.Descriptor(64);return new(Bytes(wire),budget,depth+1);}
        public string Text(int wire){var data=Bytes(wire);budget.String(data.Length);return new UTF8Encoding(false,true).GetString(data.Span);}
        public float Single(int wire){if(wire!=5||bytes.Length-position<4)throw Bad("Invalid float field.");float v=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Span[position..]));position+=4;return v;}
        public long[] Longs(int wire)
        {
            if(wire==0){budget.Descriptor(40);return [unchecked((long)Varint())];}var packed=new Reader(Bytes(wire),budget,depth);var list=new List<long>();budget.Descriptor(64);while(packed.position<packed.bytesLength){if(list.Count>=64)throw Bad("Integer vector limit.");budget.Descriptor(16);list.Add(unchecked((long)packed.Varint()));}return list.ToArray();
        }
        int bytesLength=>bytes.Length;
        public float[] Singles(int wire)
        {
            if(wire==5){budget.ChargeData(4);return [Single(wire)];}var packed=Bytes(wire);if(packed.Length%4!=0||packed.Length>MaximumBytes)throw Bad("Packed float limit.");budget.ChargeData(packed.Length);var values=new float[packed.Length/4];for(int i=0;i<values.Length;i++)values[i]=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packed.Span[(i*4)..]));return values;
        }
        public void Skip(int wire){switch(wire){case 0:Varint();break;case 1:Advance(8);break;case 2:Bytes(wire);break;case 5:Advance(4);break;default:throw Bad("Unsupported wire type.");}}
        void Advance(int length){if(bytes.Length-position<length)throw Bad("Truncated fixed field.");position+=length;}
    }
}
