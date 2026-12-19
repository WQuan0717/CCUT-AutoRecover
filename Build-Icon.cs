using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using CcutRecovery;

internal static class BuildIcon {
    static void Main(string[] args) {
        Directory.CreateDirectory(args[0]);
        var images=new List<byte[]>();
        int[] sizes={16,20,24,32,40,48,64,128,256};
        foreach(int size in sizes)using(var image=Art.Mark(size,0))using(var stream=new MemoryStream()){
            image.Save(stream,ImageFormat.Png); images.Add(stream.ToArray());
        }
        using(var writer=new BinaryWriter(File.Create(Path.Combine(args[0],"campus.ico")))){
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
            int offset=6+sizes.Length*16;
            for(int i=0;i<sizes.Length;i++){
                writer.Write((byte)sizes[i]);writer.Write((byte)sizes[i]);writer.Write((ushort)0);
                writer.Write((ushort)1);writer.Write((ushort)32);writer.Write(images[i].Length);writer.Write(offset);
                offset+=images[i].Length;
            }
            foreach(var data in images)writer.Write(data);
        }
        File.WriteAllBytes(Path.Combine(args[0],"campus.png"),images[images.Count-1]);
    }
}
