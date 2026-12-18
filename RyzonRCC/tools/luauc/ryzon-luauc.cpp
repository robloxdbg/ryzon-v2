                                                                                    
  
                                                                                                          
                                                                                                          
                                                                                            
                                                                                                        
                                             
                                                                                            
  
                                                                                                            
                                                                   
                                                                                                        

#include "Luau/BytecodeBuilder.h"
#include "Luau/BytecodeUtils.h"
#include "Luau/Compiler.h"
#include "Luau/Common.h"
#include "signer.h"

#include <cstdio>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <span>
#include <string>
#include <vector>

// The standalone compiler provides the flag normally defined by the VM loader.
LUAU_FASTFLAGVARIABLE(LuauCostModel)

namespace
{
const unsigned char Magic[8] = {0x52, 0x7A, 0x10, 0x4A, 0x5B, 0x32, 0x09, 0xE0};

struct RobloxEncoder : Luau::BytecodeEncoder
{
    void encode(uint32_t* data, size_t count) override
    {
        for (size_t i = 0; i < count;)
        {
            uint8_t op = uint8_t(data[i] & 0xff);
            int len = Luau::getOpLength(LuauOpcode(op));
            data[i] = (data[i] & ~0xffu) | uint8_t(op * 227);
            i += len;
        }
    }
};
}             

int main(int argc, char** argv)
{
    if (argc < 3 || (argc - 1) % 2 != 0)
    {
        std::fprintf(stderr, "usage: ryzon-luauc <in.lua> <out.luac> [...]\n");
        return 2;
    }

    std::filesystem::path exeDir = std::filesystem::path(argv[0]).parent_path();
    std::filesystem::path tablesDir = exeDir / "signer" / "tables";
    if (!std::filesystem::exists(tablesDir))
        tablesDir = std::filesystem::current_path() / "signer" / "tables";

    Testing::Signer signer(tablesDir);

    Luau::CompileOptions options;
    options.optimizationLevel = 1;
    options.debugLevel = 1;
    options.typeInfoLevel = 0;
    options.coverageLevel = 0;
    static const char* mutableGlobals[] = {"game", "Game", "workspace", "Workspace", "script", "shared", "plugin", "_G", nullptr};
    options.mutableGlobals = mutableGlobals;
    options.vectorLib = "Vector3";
    options.vectorCtor = "new";
    options.vectorType = "Vector3";

    int failures = 0;
    for (int i = 1; i + 1 < argc; i += 2)
    {
        std::ifstream in(argv[i], std::ios::binary);
        if (!in)
        {
            std::fprintf(stderr, "%s: cannot read\n", argv[i]);
            failures++;
            continue;
        }
        std::string source((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());

        RobloxEncoder encoder;
        std::string bytecode = Luau::compile(source, options, {}, &encoder);
        if (bytecode.empty() || bytecode[0] == 0)
        {
            std::fprintf(stderr, "%s: %s\n", argv[i], bytecode.empty() ? "empty output" : bytecode.c_str() + 1);
            failures++;
            continue;
        }

        std::vector<uint8_t> signedBc = signer.Sign(
            std::span<const uint8_t>(reinterpret_cast<const uint8_t*>(bytecode.data()), bytecode.size()));

        std::ofstream out(argv[i + 1], std::ios::binary);
        out.write(reinterpret_cast<const char*>(Magic), sizeof(Magic));
        out.write(reinterpret_cast<const char*>(signedBc.data()), std::streamsize(signedBc.size()));
    }
    return failures ? 1 : 0;
}
