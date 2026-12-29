using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace VTubeDeck;

// Spout2 SharedTextureInfo and access mutex (SpoutSenderNames.h, SpoutFrameCount.cpp).
// Open only VTube Studio's named sender, never the system's active video source.
internal static class SpoutCapture
{
    const string Sender = "VTubeStudioSpout";
    internal static bool Available()
    {
        try { using var map = Open(); return true; }
        catch (FileNotFoundException) { return false; }
    }

    static MemoryMappedFile Open() => MemoryMappedFile.OpenExisting(Sender, MemoryMappedFileRights.Read);

    internal static BitmapSource Read()
    {
        using var map = Open();
        using var info = map.CreateViewAccessor(0, 16, MemoryMappedFileAccess.Read);
        using var mutex = new Mutex(false, Sender + "_SpoutAccessMutex");
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            using var gpu = adapter;
            if (D3D11.D3D11CreateDevice(gpu, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0], out var device, out _, out var context).Failure) continue;
            using (device)
            using (context)
            {
                try { return Copy(device!, context!, info, mutex); }
                catch (SharpGen.Runtime.SharpGenException) { /* Try the next GPU. */ }
            }
        }
        throw new IOException(L.T("Не удалось получить кадр VTube Studio"));
    }

    static BitmapSource Copy(ID3D11Device device, ID3D11DeviceContext context,
        MemoryMappedViewAccessor info, Mutex mutex)
    {
        ID3D11Texture2D staging;
        try { if (!mutex.WaitOne(500)) throw new TimeoutException(); }
        catch (AbandonedMutexException) { mutex.ReleaseMutex(); throw new IOException(); }
        try
        {
            int handle = info.ReadInt32(0);
            if (handle is 0 or -1) throw new IOException();
            using var texture = device.OpenSharedResource<ID3D11Texture2D>((IntPtr)handle);
            var d = texture.Description;
            if (d.Width != info.ReadUInt32(4) || d.Height != info.ReadUInt32(8) ||
                d.Width == 0 || d.Height == 0 || (long)d.Width * d.Height > 40_000_000 ||
                d.MipLevels != 1 || d.ArraySize != 1 || d.SampleDescription.Count != 1)
                throw new IOException();
            d.Usage = ResourceUsage.Staging;
            d.BindFlags = BindFlags.None;
            d.MiscFlags = ResourceOptionFlags.None;
            d.CPUAccessFlags = CpuAccessFlags.Read;
            staging = device.CreateTexture2D(d);
            try
            {
                context.CopyResource(staging, texture);
                context.Flush();
            }
            catch { staging.Dispose(); throw; }
        }
        finally { mutex.ReleaseMutex(); }

        using (staging)
        {
            var desc = staging.Description;
            bool rgba = desc.Format is Format.R8G8B8A8_UNorm or Format.R8G8B8A8_UNorm_SRgb or Format.R8G8B8A8_Typeless;
            if (!rgba && desc.Format is not (Format.B8G8R8A8_UNorm or Format.B8G8R8A8_UNorm_SRgb or Format.B8G8R8A8_Typeless))
                throw new NotSupportedException(desc.Format.ToString());
            int w = (int)desc.Width, h = (int)desc.Height, stride = w * 4;
            var bytes = new byte[h * stride];
            var mapped = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(mapped.DataPointer + checked((int)mapped.RowPitch * y), bytes, y * stride, stride);
            }
            finally { context.Unmap(staging, 0); }
            // VTS uses premultiplied alpha. WPF expects BGRA channel order.
            if (rgba)
                for (int i = 0; i < bytes.Length; i += 4)
                    (bytes[i], bytes[i + 2]) = (bytes[i + 2], bytes[i]);
            var frame = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bytes, stride);
            frame.Freeze();
            return frame;
        }
    }
}
