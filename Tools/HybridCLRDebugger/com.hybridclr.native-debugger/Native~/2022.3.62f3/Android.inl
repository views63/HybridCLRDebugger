#if !IL2CPP_MONO_DEBUGGER || !IL2CPP_TARGET_ANDROID
#error Android Script Debugging required
#endif
#include <jni.h>
#include <vector>
extern JavaVM* sJavaVM;
extern jclass hybridPdbReader;
static bool hybridReadSymbols(const void* dll, size_t size, std::vector<char>& result)
{
    if (!size || size > 0x7fffffffu || !sJavaVM || !hybridPdbReader) return false;
    JNIEnv* env = nullptr;
    jint status = sJavaVM->GetEnv((void**)&env, JNI_VERSION_1_6);
    if (status == JNI_EDETACHED && sJavaVM->AttachCurrentThread(&env, nullptr) != JNI_OK) return false;
    if (!env) return false;
    bool ok = false;
    if (!env->ExceptionCheck()) {
        if (env->PushLocalFrame(8) == 0) {
            auto method = env->GetStaticMethodID(hybridPdbReader,"read","(Ljava/nio/ByteBuffer;)[B");
            auto bytes = method ? env->NewDirectByteBuffer(const_cast<void*>(dll),size) : nullptr;
            auto data = bytes ? (jbyteArray)env->CallStaticObjectMethod(hybridPdbReader,method,bytes) : nullptr;
            if (!env->ExceptionCheck() && data) {
                auto count = env->GetArrayLength(data);
                if (count > 0 && count <= 128*1024*1024) {
                    result.resize(count);
                    env->GetByteArrayRegion(data,0,count,(jbyte*)result.data());
                    ok = !env->ExceptionCheck();
                }
            }
            env->PopLocalFrame(nullptr);
        }
        if (env->ExceptionCheck()) env->ExceptionClear();
    }
    if (status == JNI_EDETACHED) sJavaVM->DetachCurrentThread();
    return ok;
}
