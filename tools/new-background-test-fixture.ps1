param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Fixture destination must be new.'}
New-Item -ItemType Directory -Path $root|Out-Null
# Original graph encoded from official ONNX v1.16.0 protobuf field definitions.
# This is a channel-average contract fixture, not a trained segmentation model.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Text;
public static class CtxDropOriginalMaskFixture {
    static byte[] Join(params byte[][] fields) { using var m=new MemoryStream();foreach(var f in fields)m.Write(f);return m.ToArray(); }
    static void Var(Stream m,long n) { while(n>=128){m.WriteByte((byte)((n&127)|128));n>>=7;}m.WriteByte((byte)n); }
    static byte[] V(int field,long value) { using var m=new MemoryStream();Var(m,field<<3);Var(m,value);return m.ToArray(); }
    static byte[] F(int field,byte[] bytes) { using var m=new MemoryStream();Var(m,(field<<3)|2);Var(m,bytes.Length);m.Write(bytes);return m.ToArray(); }
    static byte[] S(int field,string text)=>F(field,Encoding.UTF8.GetBytes(text));
    static byte[] Value(string name,params int[] dimensions) { using var shape=new MemoryStream();foreach(int d in dimensions)shape.Write(F(1,V(1,d)));return Join(S(1,name),F(2,F(1,Join(V(1,1),F(2,shape.ToArray()))))); }
    public static byte[] Model() {
        var axes=Join(S(1,"axes"),V(8,1),V(20,7));
        var keep=Join(S(1,"keepdims"),V(3,1),V(20,2));
        var node=Join(S(1,"input"),S(2,"mask"),S(3,"channel_average"),S(4,"ReduceMean"),F(5,axes),F(5,keep));
        var graph=Join(F(1,node),S(2,"ctxdrop_original_contract_fixture"),F(11,Value("input",1,3,320,320)),F(12,Value("mask",1,1,320,320)));
        return Join(V(1,8),S(2,"CtxDrop original test fixture"),F(7,graph),F(8,V(2,13)));
    }
    public static byte[] Image() { using var image=new MemoryStream();image.Write(Encoding.ASCII.GetBytes("P6\n320 320\n255\n"));for(int y=0;y<320;y++)for(int x=0;x<320;x++){image.WriteByte((byte)(x*255/319));image.WriteByte((byte)(y*255/319));image.WriteByte((byte)((x+y)*255/638));}return image.ToArray(); }
}
'@
[IO.File]::WriteAllBytes((Join-Path $root 'channel-average.onnx'),[CtxDropOriginalMaskFixture]::Model())
[IO.File]::WriteAllBytes((Join-Path $root 'gradient.ppm'),[CtxDropOriginalMaskFixture]::Image())
[ordered]@{schema='ctxdrop.test-fixture/1';license='MIT (original repository test data)';source='https://raw.githubusercontent.com/onnx/onnx/v1.16.0/onnx/onnx.proto3';irVersion=8;opset=13;algorithm='ReduceMean across channel axis, keepdims=1; no learned weights';qualification='Tensor and packed runtime contract only; not background-removal quality'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $root 'provenance.json') -Encoding utf8NoBOM
Get-ChildItem -LiteralPath $root -File|Get-FileHash -Algorithm SHA256|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $root 'hashes.json') -Encoding utf8NoBOM
Write-Output $root
