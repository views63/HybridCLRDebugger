#if !IL2CPP_MONO_DEBUGGER || !IL2CPP_TARGET_IOS
#error This export requires iOS Script Debugging
#endif
#include <CommonCrypto/CommonDigest.h>
#include <mach-o/dyld.h>
#include <cstdio>
#include <string>
#include <vector>

// The device loads the DLL from YooAsset, not necessarily from the original build.
static bool hybridIosSymbols(const void* dll, size_t size, std::vector<char>& result)
{
    if (!size || size > 0xffffffffu) return false;
    unsigned char digest[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(dll, static_cast<CC_LONG>(size), digest);
    const char* hex = "0123456789abcdef";
    std::string key;
    for (unsigned char b : digest) {
        key += hex[b >> 4];
        key += hex[b & 15];
    }
    char executable[4096];
    uint32_t length = sizeof(executable);
    if (_NSGetExecutablePath(executable, &length) != 0) return false;
    std::string path(executable);
    path.resize(path.find_last_of('/') + 1);
    path += "Data/Raw/HybridDebug/" + key + ".pdb";
    FILE* file = std::fopen(path.c_str(), "rb");
    if (!file) {
        std::fprintf(stderr, "[HybridDebug] No bundled PDB for %s\n", key.c_str());
        return false;
    }
    long count = std::fseek(file, 0, SEEK_END) == 0 ? std::ftell(file) : -1;
    if (count > 0 && count <= 128 * 1024 * 1024 && std::fseek(file, 0, SEEK_SET) == 0)
        result.resize(static_cast<size_t>(count));
    bool ok = !result.empty() && std::fread(result.data(), 1, result.size(), file) == result.size();
    std::fclose(file);
    std::fprintf(stderr, "[HybridDebug] PDB %s %s\n", ok ? "read" : "failed", key.c_str());
    return ok;
}
