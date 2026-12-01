using System.Runtime.InteropServices;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 通过 DXGI 枚举显卡适配器。索引顺序与 libVLC 的 --direct3d11-adapter 参数一致。
/// COM interop 失败时返回空列表，界面显示"自动"，不影响播放。
/// </summary>
public sealed class GpuService : IGpuService
{
    private readonly ILocalizationService loc;

    public GpuService(ILocalizationService localization)
    {
        loc = localization;
    }

    public IReadOnlyList<GpuOption> GetAdapters()
    {
        var result = new List<GpuOption>();
        IntPtr factory = IntPtr.Zero;
        try
        {
            var iid = IIdIDXGIFactory1;
            var hr = CreateDXGIFactory1(ref iid, out factory);
            if (hr < 0 || factory == IntPtr.Zero)
                return result;

            for (var index = 0; index < 16; index++)
            {
                var adapter = GetAdapter(factory, index);
                if (adapter == IntPtr.Zero)
                    break;

                try
                {
                    var desc = new DxgiAdapterDesc1();
                    var size = Marshal.SizeOf<DxgiAdapterDesc1>();
                    var descPtr = Marshal.AllocHGlobal(size);
                    try
                    {
                        if (GetDesc1(adapter, descPtr) >= 0)
                        {
                            desc = Marshal.PtrToStructure<DxgiAdapterDesc1>(descPtr);
                            result.Add(new GpuOption
                            {
                                Index = index,
                                Name = string.IsNullOrWhiteSpace(desc.Description)
                                    ? loc.Get("GpuAdapterIndex", index)
                                    : desc.Description
                            });
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(descPtr);
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        catch
        {
            // DXGI 不可用（如无 D3D11 环境）时返回空列表
        }
        finally
        {
            if (factory != IntPtr.Zero)
                Release(factory);
        }
        return result;
    }

    private static IntPtr GetAdapter(IntPtr factory, int index)
    {
        var adapter = IntPtr.Zero;
        // IDXGIFactory1 vtable: IUnknown(0,1,2), IDXGIObject(3-6), IDXGIFactory(7-11), IDXGIFactory1.EnumAdapters1(12)
        var vtable = Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory));
        var func = Marshal.ReadIntPtr(vtable, 12 * IntPtr.Size);
        var enumAdapters1 = (EnumAdapters1Delegate)Marshal.GetDelegateForFunctionPointer(func, typeof(EnumAdapters1Delegate));
        // HRESULT EnumAdapters1(UINT Adapter, IDXGIAdapter1** ppAdapter)
        var hr = enumAdapters1(factory, (uint)index, out adapter);
        return hr >= 0 ? adapter : IntPtr.Zero;
    }

    private static int GetDesc1(IntPtr adapter, IntPtr descPtr)
    {
        // IDXGIAdapter1 vtable: QueryInterface(0),AddRef(1),Release(2),SetPrivateData(3),
        // SetPrivateDataInterface(4),GetPrivateData(5),GetParent(6),EnumOutputs(7),GetDesc(8),CheckInterfaceSupport(9),GetDesc1(10)
        var vtable = Marshal.ReadIntPtr(Marshal.ReadIntPtr(adapter));
        var func = Marshal.ReadIntPtr(vtable, 10 * IntPtr.Size);
        var getDesc1 = (GetDesc1Delegate)Marshal.GetDelegateForFunctionPointer(func, typeof(GetDesc1Delegate));
        return getDesc1(adapter, descPtr);
    }

    private static int Release(IntPtr comObject)
    {
        var vtable = Marshal.ReadIntPtr(Marshal.ReadIntPtr(comObject));
        var func = Marshal.ReadIntPtr(vtable, 2 * IntPtr.Size); // Release 是第 3 个槽
        var release = (ReleaseDelegate)Marshal.GetDelegateForFunctionPointer(func, typeof(ReleaseDelegate));
        return release(comObject);
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr self, uint adapter, out IntPtr ppAdapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr self, IntPtr desc);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReleaseDelegate(IntPtr self);

    private static readonly Guid IIdIDXGIFactory1 = new("770AAE78-F26F-4DBA-A829-253C83D1B175");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }
}
