                                                                                                               
                                                                               
  
                                                                                                                 
                                      
                                                                                              
#include "lua.h"
#include "lualib.h"
#include "luacode.h"

#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <windows.h>
#define RYZ_API extern "C" __declspec(dllexport)
static long long ryz_now_ms() { return (long long)GetTickCount64(); }
#else
#include <time.h>
#define RYZ_API extern "C" __attribute__((visibility("default")))
#define __cdecl
static long long ryz_now_ms()
{
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}
#endif

typedef int(__cdecl* ryz_callback)(lua_State* L, int id);

static ryz_callback g_callback;
static volatile long long g_deadline;                                                                                

static int ryz_tramp(lua_State* L)
{
    int id = lua_tointeger(L, lua_upvalueindex(1));
    int r = g_callback ? g_callback(L, id) : 0;
    if (r < 0)
        lua_error(L);
    return r;
}

static void ryz_interrupt(lua_State* L, int gc)
{
    if (gc >= 0)
        return;
    long long d = g_deadline;
    if (d != 0 && ryz_now_ms() > d)
    {
        g_deadline = 0;
        luaL_error(L, "Script timeout: exhausted allowed execution time");
    }
}

static char* ryz_compile_raw(const char* src, size_t len, size_t* outlen)
{
    lua_CompileOptions o;
    memset(&o, 0, sizeof(o));
    o.optimizationLevel = 1;
    o.debugLevel = 1;
    return luau_compile(src, len, &o, outlen);
}

                                                                              
static const char* kInstMt = "ryz.instmt";

static int ryz_mkproxy(lua_State* L)
{
    double id = luaL_checknumber(L, 1);
    double* p = (double*)lua_newuserdatatagged(L, sizeof(double), 1);
    *p = id;
    lua_getfield(L, LUA_REGISTRYINDEX, kInstMt);
    lua_setmetatable(L, -2);
    return 1;
}

static int ryz_proxyid(lua_State* L)
{
    double* p = (double*)lua_touserdatatagged(L, 1, 1);
    if (!p)
    {
        lua_pushnil(L);
        return 1;
    }
    lua_pushnumber(L, *p);
    return 1;
}

static int ryz_setinstmt(lua_State* L)
{
    luaL_checktype(L, 1, LUA_TTABLE);
    lua_pushvalue(L, 1);
    lua_setfield(L, LUA_REGISTRYINDEX, kInstMt);
    return 0;
}

RYZ_API void ryz_setcallback(ryz_callback cb)
{
    g_callback = cb;
}

RYZ_API lua_State* ryz_open()
{
    lua_State* L = luaL_newstate();
    luaL_openlibs(L);
    lua_callbacks(L)->interrupt = ryz_interrupt;
    lua_pushcfunction(L, ryz_mkproxy, "__mkproxy");
    lua_setglobal(L, "__mkproxy");
    lua_pushcfunction(L, ryz_proxyid, "__proxyid");
    lua_setglobal(L, "__proxyid");
    lua_pushcfunction(L, ryz_setinstmt, "__setinstmt");
    lua_setglobal(L, "__setinstmt");
    return L;
}

RYZ_API void ryz_close(lua_State* L)
{
    lua_close(L);
}

RYZ_API void ryz_setdeadline(long long msFromNow)
{
    g_deadline = msFromNow > 0 ? ryz_now_ms() + msFromNow : 0;
}

                                                                                                         
RYZ_API void ryz_regfn(lua_State* L, const char* tableName, const char* name, int id)
{
    lua_getglobal(L, tableName);
    if (lua_type(L, -1) != LUA_TTABLE)
    {
        lua_pop(L, 1);
        lua_newtable(L);
        lua_pushvalue(L, -1);
        lua_setglobal(L, tableName);
    }
    lua_pushinteger(L, id);
    lua_pushcclosure(L, ryz_tramp, name, 1);
    lua_setfield(L, -2, name);
    lua_pop(L, 1);
}

static void copy_error(lua_State* L, char* err, int errlen)
{
    if (err && errlen > 0)
    {
        size_t n = 0;
        const char* m = lua_tolstring(L, -1, &n);
        if (!m)
        {
            m = "(non-string error)";
            n = strlen(m);
        }
        if (n >= (size_t)errlen)
            n = errlen - 1;
        memcpy(err, m, n);
        err[n] = 0;
    }
}

                                                                      
RYZ_API int ryz_dostring(lua_State* L, const char* chunkname, const char* src, size_t len, char* err, int errlen)
{
    size_t bclen = 0;
    char* bc = ryz_compile_raw(src, len, &bclen);
    int top = lua_gettop(L);
    int r = luau_load(L, chunkname, bc, bclen, 0);
    free(bc);
    if (r == 0)
        r = lua_pcall(L, 0, 0, 0);
    if (r != 0)
        copy_error(L, err, errlen);
    lua_settop(L, top);
    return r;
}

                                                                                   
RYZ_API int ryz_callglobal(lua_State* L, const char* fn, int nargs, char* err, int errlen)
{
    int base = lua_gettop(L) - nargs;
    lua_getglobal(L, fn);
    lua_insert(L, base + 1);
    int r = lua_pcall(L, nargs, 0, 0);
    if (r != 0)
        copy_error(L, err, errlen);
    lua_settop(L, base);
    return r;
}

                                                                                         
                                                                                                      
RYZ_API int ryz_loadchunk(lua_State* L, const char* chunkname, const char* src, size_t len, int envIdx)
{
    if (envIdx < 0 && envIdx > LUA_REGISTRYINDEX)
        envIdx = lua_gettop(L) + envIdx + 1;
    size_t bclen = 0;
    char* bc = ryz_compile_raw(src, len, &bclen);
    int r = luau_load(L, chunkname, bc, bclen, envIdx);
    free(bc);
    return r == 0 ? 0 : 1;
}

RYZ_API int ryz_gc(lua_State* L)
{
    return lua_gc(L, LUA_GCCOUNT, 0);
}
