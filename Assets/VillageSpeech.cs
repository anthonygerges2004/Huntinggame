using System.Runtime.InteropServices;
using UnityEngine;

// Subtitles remain available on platforms without the Windows system voice.
internal static class VillageSpeech
{
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
    [DllImport("VillageVoice", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SpeakLine(string words, int volume, int rate);
    [DllImport("VillageVoice")] static extern int VoiceBusy();
    [DllImport("VillageVoice")] static extern void EndVoice();
    static bool available = true;
    static bool started;
#endif
    public static void Say(string words, bool hunter = false)
    {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        if (!available || System.IntPtr.Size != 8 || GameSettings.Volume <= 0f) return;
        try { started = SpeakLine(words, Mathf.RoundToInt(Mathf.Clamp01(GameSettings.Volume) * 100), hunter ? 1 : 0) != 0; }
        catch (System.DllNotFoundException) { available = false; }
#endif
    }

    public static bool Busy
    {
        get
        {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            return started && VoiceBusy() != 0;
#else
            return false;
#endif
        }
    }

    public static void Stop()
    {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        if (available && started) EndVoice();
        started = false;
#endif
    }
}
