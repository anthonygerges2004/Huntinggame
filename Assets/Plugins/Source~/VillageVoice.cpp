// Windows x64 Unity plugin. Build with cl /LD /O2 /MT VillageVoice.cpp ole32.lib sapi.lib
#include <windows.h>
#include <sapi.h>

static ISpVoice* voice = nullptr;
static bool initialized = false;

extern "C" __declspec(dllexport) int SpeakLine(const wchar_t* text, int volume, int rate)
{
    if (!voice)
    {
        HRESULT hr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
        initialized = SUCCEEDED(hr);
        if (FAILED(hr) && hr != RPC_E_CHANGED_MODE) return 0;
        if (FAILED(CoCreateInstance(CLSID_SpVoice, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&voice))))
        {
            if (initialized) CoUninitialize();
            initialized = false;
            return 0;
        }
    }
    voice->SetVolume(static_cast<USHORT>(volume));
    voice->SetRate(rate);
    return SUCCEEDED(voice->Speak(text, SPF_ASYNC | SPF_PURGEBEFORESPEAK | SPF_IS_NOT_XML, nullptr));
}

extern "C" __declspec(dllexport) int VoiceBusy()
{
    return voice && voice->WaitUntilDone(0) == S_FALSE;
}

extern "C" __declspec(dllexport) void EndVoice()
{
    if (voice)
    {
        voice->Speak(nullptr, SPF_PURGEBEFORESPEAK, nullptr);
        voice->Release();
        voice = nullptr;
    }
    if (initialized) CoUninitialize();
    initialized = false;
}
