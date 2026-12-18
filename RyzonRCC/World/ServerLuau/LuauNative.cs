using System.Runtime.InteropServices;
using System.Text;

namespace RyzonRCC.World.ServerLuau;

                                                                                                              
static unsafe class LuauNative
{
    const string Dll = "ryzon-luau";

    public const int TNIL = 0, TBOOLEAN = 1, TLIGHTUSERDATA = 2, TNUMBER = 3, TVECTOR = 4, TSTRING = 5,
        TTABLE = 6, TFUNCTION = 7, TUSERDATA = 8, TTHREAD = 9, TBUFFER = 10;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int HostCallback(IntPtr L, int id);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void ryz_setcallback(HostCallback cb);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr ryz_open();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void ryz_close(IntPtr L);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void ryz_setdeadline(long msFromNow);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int ryz_gc(IntPtr L);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern void ryz_regfn(IntPtr L, byte* table, byte* name, int id);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern int ryz_dostring(IntPtr L, byte* chunk, byte* src, nuint len, byte* err, int errlen);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern int ryz_callglobal(IntPtr L, byte* fn, int nargs, byte* err, int errlen);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern int ryz_loadchunk(IntPtr L, byte* chunk, byte* src, nuint len, int envIdx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lua_gettop(IntPtr L);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_settop(IntPtr L, int idx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushvalue(IntPtr L, int idx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lua_type(IntPtr L, int idx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern double lua_tonumberx(IntPtr L, int idx, IntPtr isnum);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lua_toboolean(IntPtr L, int idx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern byte* lua_tolstring(IntPtr L, int idx, out nuint len);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushnil(IntPtr L);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushnumber(IntPtr L, double n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_pushboolean(IntPtr L, int b);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void lua_pushlstring(IntPtr L, byte* s, nuint len);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_createtable(IntPtr L, int narr, int nrec);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lua_rawseti(IntPtr L, int idx, int n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lua_objlen(IntPtr L, int idx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lua_checkstack(IntPtr L, int sz);

    public static void Register(IntPtr L, string table, string name, int id)
    {
        var t = Encoding.UTF8.GetBytes(table + "\0");
        var n = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* tp = t) fixed (byte* np = n) ryz_regfn(L, tp, np, id);
    }

    public static string? DoString(IntPtr L, string chunkName, string source)
    {
        var c = Encoding.UTF8.GetBytes(chunkName + "\0");
        var s = Encoding.UTF8.GetBytes(source);
        var err = new byte[2048];
        int r;
        fixed (byte* cp = c) fixed (byte* sp = s) fixed (byte* ep = err)
            r = ryz_dostring(L, cp, sp, (nuint)s.Length, ep, err.Length);
        return r == 0 ? null : CString(err);
    }

                                                                                                                      
    public static string? CallGlobal(IntPtr L, string fn, int nargs)
    {
        var f = Encoding.UTF8.GetBytes(fn + "\0");
        var err = new byte[2048];
        int r;
        fixed (byte* fp = f) fixed (byte* ep = err) r = ryz_callglobal(L, fp, nargs, ep, err.Length);
        return r == 0 ? null : CString(err);
    }

                                                                                                                      
                                                              
    public static bool LoadChunk(IntPtr L, string chunkName, string source, int envIdx)
    {
        var c = Encoding.UTF8.GetBytes(chunkName + "\0");
        var s = Encoding.UTF8.GetBytes(source);
        fixed (byte* cp = c) fixed (byte* sp = s) return ryz_loadchunk(L, cp, sp, (nuint)s.Length, envIdx) == 0;
    }

    public static string? ToStr(IntPtr L, int idx)
    {
        var p = lua_tolstring(L, idx, out var len);
        return p == null ? null : Encoding.UTF8.GetString(p, (int)len);
    }

    public static double ToNum(IntPtr L, int idx) => lua_tonumberx(L, idx, IntPtr.Zero);
    public static bool ToBool(IntPtr L, int idx) => lua_toboolean(L, idx) != 0;

    public static void PushStr(IntPtr L, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        fixed (byte* p = b) lua_pushlstring(L, p, (nuint)b.Length);
    }

    static string CString(byte[] buf)
    {
        int n = Array.IndexOf(buf, (byte)0);
        return Encoding.UTF8.GetString(buf, 0, n < 0 ? buf.Length : n);
    }
}
