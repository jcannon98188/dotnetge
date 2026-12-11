using System.Runtime.InteropServices;
using System.Text;

namespace Spike;

/// <summary>
/// Test oracle only: calls the real DXC validator (dxcompiler.dll, which loads dxil.dll) through raw COM vtable function pointers.
/// Never shipped; the emitter itself has no dependency on this.
/// </summary>
public static unsafe class DxcValidator
{
    const string Dir = @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\";

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint LoadLibraryW(string path);
    [DllImport("kernel32")] static extern nint GetProcAddress(nint h, string name);

    static nint _create;

    static void Init()
    {
        if (_create != 0) return;
        LoadLibraryW(Dir + "dxil.dll");
        var h = LoadLibraryW(Dir + "dxcompiler.dll");
        _create = GetProcAddress(h, "DxcCreateInstance");
        if (_create == 0) throw new Exception("DxcCreateInstance not found");
    }

    static void* Slot(void* obj, int i) => (*(void***)obj)[i];

    static void* Create(Guid clsid, Guid iid)
    {
        Init();
        void* p;
        int hr = ((delegate* unmanaged<Guid*, Guid*, void**, int>)_create)(&clsid, &iid, &p);
        if (hr < 0) throw new Exception($"DxcCreateInstance hr=0x{hr:x8}");
        return p;
    }

    static string BlobText(void* blob)
    {
        if (blob == null) return "";
        var ptr = ((delegate* unmanaged<void*, byte*>)Slot(blob, 3))(blob);
        var size = ((delegate* unmanaged<void*, nuint>)Slot(blob, 4))(blob);
        return size == 0 || ptr == null ? "" : Encoding.UTF8.GetString(ptr, (int)size);
    }

    /// <summary>Validates a container. flags 0 = check only (including the hash); 1 = in-place edit (validator signs and returns the fixed container).</summary>
    public static (bool ok, string message, byte[] signed) Validate(byte[] container, uint flags = 0)
    {
        var utils = Create(new Guid("6245d6af-66e0-48fd-80b4-4d271796748c"), new Guid("4605C4CB-2019-492A-ADA4-65F20BB7D67F"));
        var validator = Create(new Guid("8CA3E215-F728-4CF3-8CDD-88AF917587A1"), new Guid("A6E82BD2-1FD7-4826-9811-2857E797F49A"));
        void* blob;
        fixed (byte* p = container)
        {
            int hr = ((delegate* unmanaged<void*, void*, uint, uint, void**, int>)Slot(utils, 6))(utils, p, (uint)container.Length, 0, &blob);
            if (hr < 0) throw new Exception($"CreateBlob hr=0x{hr:x8}");
        }
        void* res;
        int hr2 = ((delegate* unmanaged<void*, void*, uint, void**, int>)Slot(validator, 3))(validator, blob, flags, &res);
        if (hr2 < 0) throw new Exception($"Validate hr=0x{hr2:x8}");
        int status;
        ((delegate* unmanaged<void*, int*, int>)Slot(res, 3))(res, &status);
        void* err;
        ((delegate* unmanaged<void*, void**, int>)Slot(res, 5))(res, &err);
        string msg = BlobText(err);
        byte[] signed = null;
        if (status >= 0 && flags != 0)
        {
            void* rb;
            ((delegate* unmanaged<void*, void**, int>)Slot(res, 4))(res, &rb);
            if (rb != null)
            {
                var ptr = ((delegate* unmanaged<void*, byte*>)Slot(rb, 3))(rb);
                var size = ((delegate* unmanaged<void*, nuint>)Slot(rb, 4))(rb);
                signed = new ReadOnlySpan<byte>(ptr, (int)size).ToArray();
            }
        }
        // blob/validator/utils/result intentionally not released: throwaway harness
        return (status >= 0, msg, signed);
    }
}
