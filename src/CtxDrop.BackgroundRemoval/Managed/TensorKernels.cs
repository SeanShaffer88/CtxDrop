using System.Numerics;

namespace CtxDrop.BackgroundRemoval.Managed;

internal static class TensorKernels
{
    internal const int Tile=64,MaximumK=128*3*3;
    internal static void Conv(float[] arena,PlannedNode node,float[][] scratch,CancellationToken ct,bool scalar=false)
    {
        var input=node.Inputs[0];var weight=node.Inputs[1];var bias=node.Inputs[2].Constant!;var output=node.Output;
        int channels=input.Shape[1],height=input.Shape[2],width=input.Shape[3],outputs=output.Shape[1],kernel=weight.Shape[2],dilation=node.Dilation;
        if(scalar){ConvScalar(arena,input.Offset,arena,output.Offset,weight.Constant!,bias,channels,height,width,outputs,kernel,dilation,ct);return;}
        int spatial=height*width,k=channels*kernel*kernel,tiles=(spatial+Tile-1)/Tile,workers=Math.Min(scratch.Length,tiles);
        Parallel.For(0,workers,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=workers},worker=>
        {
            var column=scratch[worker];
            for(int tile=worker;tile<tiles;tile+=workers)
            {
                ct.ThrowIfCancellationRequested();int first=tile*Tile,count=Math.Min(Tile,spatial-first),pad=kernel==3?dilation:0;
                int row=0;
                for(int c=0;c<channels;c++)for(int ky=0;ky<kernel;ky++)for(int kx=0;kx<kernel;kx++,row++)
                {
                    int columnStart=row*Tile;
                    for(int p=0;p<count;p++)
                    {
                        int location=first+p,y=location/width+ky*dilation-pad,x=location%width+kx*dilation-pad;
                        column[columnStart+p]=(uint)y<(uint)height&&(uint)x<(uint)width?arena[input.Offset+c*spatial+y*width+x]:0;
                    }
                }
                var weights=weight.Constant!;int lanes=Vector<float>.Count;
                for(int oc=0;oc<outputs;oc+=4)
                {
                    ct.ThrowIfCancellationRequested();int block=Math.Min(4,outputs-oc),p=0;
                    if(Vector.IsHardwareAccelerated)
                    for(;p+lanes<=count;p+=lanes)
                    {
                        var s0=new Vector<float>(bias[oc]);var s1=block>1?new Vector<float>(bias[oc+1]):default;
                        var s2=block>2?new Vector<float>(bias[oc+2]):default;var s3=block>3?new Vector<float>(bias[oc+3]):default;
                        for(int j=0;j<k;j++)
                        {
                            var x=new Vector<float>(column,j*Tile+p);
                            s0=Vector.FusedMultiplyAdd(x,new Vector<float>(weights[oc*k+j]),s0);
                            if(block>1)s1=Vector.FusedMultiplyAdd(x,new Vector<float>(weights[(oc+1)*k+j]),s1);
                            if(block>2)s2=Vector.FusedMultiplyAdd(x,new Vector<float>(weights[(oc+2)*k+j]),s2);
                            if(block>3)s3=Vector.FusedMultiplyAdd(x,new Vector<float>(weights[(oc+3)*k+j]),s3);
                        }
                        s0.CopyTo(arena,output.Offset+oc*spatial+first+p);
                        if(block>1)s1.CopyTo(arena,output.Offset+(oc+1)*spatial+first+p);
                        if(block>2)s2.CopyTo(arena,output.Offset+(oc+2)*spatial+first+p);
                        if(block>3)s3.CopyTo(arena,output.Offset+(oc+3)*spatial+first+p);
                    }
                    for(;p<count;p++)for(int b=0;b<block;b++)
                    {float sum=bias[oc+b];for(int j=0;j<k;j++)sum=MathF.FusedMultiplyAdd(column[j*Tile+p],weights[(oc+b)*k+j],sum);arena[output.Offset+(oc+b)*spatial+first+p]=sum;}
                }
            }
        });
    }
    internal static void ConvScalar(float[] input,int inputOffset,float[] output,int outputOffset,float[] weight,float[] bias,int channels,int height,int width,int outputs,int kernel,int dilation,CancellationToken ct)
    {
        int spatial=height*width,k=channels*kernel*kernel,pad=kernel==3?dilation:0;
        for(int oc=0;oc<outputs;oc++)for(int y=0;y<height;y++)
        {
            ct.ThrowIfCancellationRequested();
            for(int x=0;x<width;x++)
            {
                float sum=bias[oc];int j=0;
                for(int c=0;c<channels;c++)for(int ky=0;ky<kernel;ky++)for(int kx=0;kx<kernel;kx++,j++)
                {int iy=y+ky*dilation-pad,ix=x+kx*dilation-pad;float value=(uint)iy<(uint)height&&(uint)ix<(uint)width?input[inputOffset+c*spatial+iy*width+ix]:0;sum=MathF.FusedMultiplyAdd(value,weight[oc*k+j],sum);}
                output[outputOffset+oc*spatial+y*width+x]=sum;
            }
        }
    }
    internal static void Elementwise(float[] arena,PlannedNode n,CancellationToken ct)
    {
        int a=n.Inputs[0].Offset,b=n.Inputs.Length>1?n.Inputs[1].Offset:0,o=n.Output.Offset,count=n.Output.Elements;
        for(int i=0;i<count;i++)
        {
            if((i&16383)==0)ct.ThrowIfCancellationRequested();float x=arena[a+i];
            arena[o+i]=n.Node.Op switch{"Relu"=>MathF.Max(x,0),"Add"=>x+arena[b+i],"Sigmoid"=>x>=0?1/(1+MathF.Exp(-x)):MathF.Exp(x)/(1+MathF.Exp(x)),_=>throw OnnxReader.Bad("Unknown elementwise operator.")};
        }
    }
    internal static void Pool(float[] arena,PlannedNode n,CancellationToken ct)
    {
        var a=n.Inputs[0];var o=n.Output;int h=a.Shape[2],w=a.Shape[3],oh=o.Shape[2],ow=o.Shape[3];
        for(int c=0;c<a.Shape[1];c++)for(int y=0;y<oh;y++)
        {
            ct.ThrowIfCancellationRequested();for(int x=0;x<ow;x++)
            {
                float max=float.NegativeInfinity;
                for(int ky=0;ky<2;ky++)for(int kx=0;kx<2;kx++){int iy=y*2+ky,ix=x*2+kx;if(iy<h&&ix<w)max=MathF.Max(max,arena[a.Offset+c*h*w+iy*w+ix]);}
                arena[o.Offset+c*oh*ow+y*ow+x]=max;
            }
        }
    }
    internal static void Resize(float[] arena,PlannedNode n,CancellationToken ct)
    {
        var a=n.Inputs[0];var o=n.Output;int h=a.Shape[2],w=a.Shape[3],oh=o.Shape[2],ow=o.Shape[3];float sy=(float)oh/h,sx=(float)ow/w;
        for(int c=0;c<a.Shape[1];c++)for(int y=0;y<oh;y++)
        {
            ct.ThrowIfCancellationRequested();float fy=oh==1?0:Math.Clamp((y+.5f)/sy-.5f,0,h-1);int y0=(int)fy,y1=Math.Min(y0+1,h-1);float dy=fy-y0;
            for(int x=0;x<ow;x++)
            {
                float fx=ow==1?0:Math.Clamp((x+.5f)/sx-.5f,0,w-1);int x0=(int)fx,x1=Math.Min(x0+1,w-1);float dx=fx-x0;int start=a.Offset+c*h*w;
                float top=(1-dx)*arena[start+y0*w+x0]+dx*arena[start+y0*w+x1],bottom=(1-dx)*arena[start+y1*w+x0]+dx*arena[start+y1*w+x1];
                arena[o.Offset+c*oh*ow+y*ow+x]=(1-dy)*top+dy*bottom;
            }
        }
    }
    internal static void Concat(float[] arena,PlannedNode n,CancellationToken ct)
    {int offset=n.Output.Offset;foreach(var input in n.Inputs){ct.ThrowIfCancellationRequested();Array.Copy(arena,input.Offset,arena,offset,input.Elements);offset+=input.Elements;}}
    internal static void Mean(float[] arena,PlannedNode n,CancellationToken ct)
    {
        var input=n.Inputs[0];int spatial=input.Shape[2]*input.Shape[3];for(int p=0;p<spatial;p++)
        {if((p&16383)==0)ct.ThrowIfCancellationRequested();float sum=0;for(int c=0;c<input.Shape[1];c++)sum+=arena[input.Offset+c*spatial+p];arena[n.Output.Offset+p]=sum/input.Shape[1];}
    }
}