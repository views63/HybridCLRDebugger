#if !IL2CPP_MONO_DEBUGGER || !IL2CPP_TARGET_WINDOWS
#error Windows Script Debugging required
#endif
#include <windows.h>
#include <bcrypt.h>
#include <vector>
#include <string>
#include <cstdio>
#pragma comment(lib, "bcrypt.lib")
static bool hybridReadSymbols(const void* dll, size_t size, std::vector<char>& result)
{
    if (!size || size > 0xffffffffu) return false;
    BYTE digest[32];
    BCRYPT_ALG_HANDLE alg = nullptr;
    if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, nullptr, 0) < 0) return false;
    BCRYPT_HASH_HANDLE hash = nullptr;
    bool ok = BCryptCreateHash(alg, &hash, nullptr, 0, nullptr, 0, 0) >= 0 &&
        BCryptHashData(hash, (PUCHAR)dll, (ULONG)size, 0) >= 0 &&
        BCryptFinishHash(hash, digest, sizeof(digest), 0) >= 0;
    if (hash) BCryptDestroyHash(hash);
    BCryptCloseAlgorithmProvider(alg, 0);
    if (!ok) return false;
    wchar_t exe[32768];
    DWORD length = GetModuleFileNameW(nullptr, exe, 32768);
    if (!length || length >= 32768) return false;
    std::wstring path(exe, length);
    path.resize(path.find_last_of(L"/\\")+1);
    path += L"HybridDebug/";
    for (BYTE b : digest) {
        path += L"0123456789abcdef"[b >> 4];
        path += L"0123456789abcdef"[b & 15];
    }
    FILE* file = nullptr;
    if (_wfopen_s(&file, (path+L".pdb").c_str(), L"rb") || !file) return false;
    long count = std::fseek(file, 0, SEEK_END) == 0 ? std::ftell(file) : -1;
    if (count > 0 && count <= 128 * 1024 * 1024 && !std::fseek(file,0,SEEK_SET))
        result.resize((size_t)count);
    ok = !result.empty() && std::fread(result.data(),1,result.size(),file)==result.size();
    std::fclose(file);
    return ok;
}
