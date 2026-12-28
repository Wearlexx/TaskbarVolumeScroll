using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarVolumeScroll
{
    public class AudioSessionInfo
    {
        public uint ProcessId { get; set; }
        public string ProcessName { get; set; }
        public string ExecutablePath { get; set; }
        public string FileDescription { get; set; }
        public string ProductName { get; set; }
        public string Aumid { get; set; }
        public string DisplayName { get; set; }
        public string SessionId { get; set; }
        public float Volume { get; set; }
        public bool IsMuted { get; set; }
        public bool IsSystemSounds { get; set; }
        public int State { get; set; }
        public float PeakLevel { get; set; }
    }

    public static class ProcessUtils
    {
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, StringBuilder applicationUserModelId);

        public static string GetExecutablePath(uint pid)
        {
            if (pid == 0)
            {
                return string.Empty;
            }

            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
            {
                return string.Empty;
            }

            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(hProc, 0, sb, ref size))
                {
                    return sb.ToString();
                }
            }
            catch
            {
            }
            finally
            {
                CloseHandle(hProc);
            }

            return string.Empty;
        }

        public static string GetAumid(uint pid)
        {
            if (pid == 0)
            {
                return string.Empty;
            }

            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
            {
                return string.Empty;
            }

            try
            {
                uint len = 0;
                int res = GetApplicationUserModelId(hProc, ref len, null);
                if (res == ERROR_INSUFFICIENT_BUFFER && len > 0)
                {
                    StringBuilder sb = new StringBuilder((int)len);
                    res = GetApplicationUserModelId(hProc, ref len, sb);
                    if (res == 0)
                    {
                        return sb.ToString();
                    }
                }
            }
            catch
            {
            }
            finally
            {
                CloseHandle(hProc);
            }

            return string.Empty;
        }

        public static void GetVersionStrings(string exePath, out string fileDescription, out string productName)
        {
            fileDescription = string.Empty;
            productName = string.Empty;
            if (string.IsNullOrEmpty(exePath))
            {
                return;
            }

            try
            {
                if (File.Exists(exePath))
                {
                    FileVersionInfo info = FileVersionInfo.GetVersionInfo(exePath);
                    if (info != null)
                    {
                        fileDescription = info.FileDescription ?? string.Empty;
                        productName = info.ProductName ?? string.Empty;
                    }
                }
            }
            catch
            {
            }
        }

        public static string GetProcessNameSafe(uint pid, string exePath)
        {
            if (!string.IsNullOrEmpty(exePath))
            {
                try
                {
                    return Path.GetFileNameWithoutExtension(exePath);
                }
                catch
                {
                }
            }

            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName ?? string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    public class AudioManager
    {
        private const int eRender = 0;
        private const int eMultimedia = 1;
        private const int CLSCTX_ALL = 23;
        private const int AudioSessionStateExpired = 2;

        private static readonly Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        public string LastMatchedExePath { get; private set; }

        public List<AudioSessionInfo> ListSessions()
        {
            List<AudioSessionInfo> result = new List<AudioSessionInfo>();
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object mgrObj = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator sessionEnum = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                int hr = enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device);
                if (hr != 0 || device == null)
                {
                    return result;
                }

                Guid iid = IID_IAudioSessionManager2;
                hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj);
                if (hr != 0 || mgrObj == null)
                {
                    return result;
                }

                mgr = (IAudioSessionManager2)mgrObj;
                hr = mgr.GetSessionEnumerator(out sessionEnum);
                if (hr != 0 || sessionEnum == null)
                {
                    return result;
                }

                int count;
                hr = sessionEnum.GetCount(out count);
                if (hr != 0)
                {
                    return result;
                }

                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl control = null;
                    IAudioSessionControl2 control2 = null;
                    ISimpleAudioVolume simpleVol = null;

                    try
                    {
                        hr = sessionEnum.GetSession(i, out control);
                        if (hr != 0 || control == null)
                        {
                            continue;
                        }

                        int state;
                        if (control.GetState(out state) != 0 || state == AudioSessionStateExpired)
                        {
                            continue;
                        }

                        control2 = control as IAudioSessionControl2;
                        if (control2 == null)
                        {
                            continue;
                        }

                        bool isSysSounds = (control2.IsSystemSoundsSession() == 0);
                        if (isSysSounds)
                        {
                            continue;
                        }

                        uint pid = 0;
                        control2.GetProcessId(out pid);
                        if (pid == 0)
                        {
                            continue;
                        }

                        string displayName = string.Empty;
                        try
                        {
                            control2.GetDisplayName(out displayName);
                        }
                        catch
                        {
                        }

                        string sessionId = string.Empty;
                        try
                        {
                            control2.GetSessionIdentifier(out sessionId);
                        }
                        catch
                        {
                        }

                        float volume = 0f;
                        bool isMuted = false;
                        simpleVol = control as ISimpleAudioVolume;
                        if (simpleVol != null)
                        {
                            simpleVol.GetMasterVolume(out volume);
                            simpleVol.GetMute(out isMuted);
                        }

                        float peak = 0f;
                        IAudioMeterInformation meter = null;
                        try
                        {
                            meter = control as IAudioMeterInformation;
                            if (meter != null)
                            {
                                meter.GetPeakValue(out peak);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            ReleaseComObject(meter);
                        }

                        string exePath = ProcessUtils.GetExecutablePath(pid);
                        string procName = ProcessUtils.GetProcessNameSafe(pid, exePath);
                        string aumid = ProcessUtils.GetAumid(pid);
                        string fileDesc;
                        string prodName;
                        ProcessUtils.GetVersionStrings(exePath, out fileDesc, out prodName);

                        AudioSessionInfo info = new AudioSessionInfo();
                        info.ProcessId = pid;
                        info.ProcessName = procName;
                        info.ExecutablePath = exePath;
                        info.FileDescription = fileDesc;
                        info.ProductName = prodName;
                        info.Aumid = aumid;
                        info.DisplayName = displayName ?? string.Empty;
                        info.SessionId = sessionId ?? string.Empty;
                        info.Volume = volume;
                        info.IsMuted = isMuted;
                        info.IsSystemSounds = false;
                        info.State = state;
                        info.PeakLevel = peak;
                        result.Add(info);
                    }
                    catch
                    {
                    }
                    finally
                    {
                        ReleaseComObject(simpleVol);
                        ReleaseComObject(control2);
                        ReleaseComObject(control);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                ReleaseComObject(sessionEnum);
                ReleaseComObject(mgr);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }

            return result;
        }

        public bool AdjustSessionsVolume(
            HashSet<uint> targetPids,
            HashSet<string> targetExePaths,
            HashSet<string> targetProcessNames,
            int deltaPercent,
            out float newVolume,
            out bool isMuted)
        {
            newVolume = 0f;
            isMuted = false;
            LastMatchedExePath = string.Empty;
            bool matchedAny = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object mgrObj = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator sessionEnum = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioSessionManager2;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                {
                    return false;
                }

                mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null)
                {
                    return false;
                }

                int count;
                if (sessionEnum.GetCount(out count) != 0)
                {
                    return false;
                }

                Guid eventContext = Guid.Empty;
                List<float> updatedVolumes = new List<float>();

                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl control = null;
                    IAudioSessionControl2 control2 = null;
                    ISimpleAudioVolume simpleVol = null;

                    try
                    {
                        if (sessionEnum.GetSession(i, out control) != 0 || control == null)
                        {
                            continue;
                        }

                        int state;
                        if (control.GetState(out state) != 0 || state == AudioSessionStateExpired)
                        {
                            continue;
                        }

                        control2 = control as IAudioSessionControl2;
                        if (control2 == null)
                        {
                            continue;
                        }

                        if (control2.IsSystemSoundsSession() == 0)
                        {
                            continue;
                        }

                        uint pid = 0;
                        control2.GetProcessId(out pid);
                        if (pid == 0)
                        {
                            continue;
                        }

                        bool match = false;
                        string matchedExe = string.Empty;
                        if (targetPids != null && targetPids.Contains(pid))
                        {
                            match = true;
                        }

                        if (!match && ((targetExePaths != null && targetExePaths.Count > 0) || (targetProcessNames != null && targetProcessNames.Count > 0)))
                        {
                            string exePath = ProcessUtils.GetExecutablePath(pid);
                            if (!string.IsNullOrEmpty(exePath) && targetExePaths != null && targetExePaths.Contains(exePath))
                            {
                                match = true;
                                matchedExe = exePath;
                            }
                            else
                            {
                                string procName = ProcessUtils.GetProcessNameSafe(pid, exePath);
                                if (!string.IsNullOrEmpty(procName) && targetProcessNames != null && targetProcessNames.Contains(procName))
                                {
                                    match = true;
                                    matchedExe = exePath;
                                }
                            }
                        }

                        if (!match)
                        {
                            continue;
                        }

                        if (string.IsNullOrEmpty(LastMatchedExePath))
                        {
                            if (string.IsNullOrEmpty(matchedExe))
                            {
                                matchedExe = ProcessUtils.GetExecutablePath(pid);
                            }
                            if (!string.IsNullOrEmpty(matchedExe))
                            {
                                LastMatchedExePath = matchedExe;
                            }
                        }

                        simpleVol = control as ISimpleAudioVolume;
                        if (simpleVol == null)
                        {
                            continue;
                        }

                        float curVol;
                        bool curMute;
                        if (simpleVol.GetMasterVolume(out curVol) != 0)
                        {
                            continue;
                        }
                        simpleVol.GetMute(out curMute);

                        int curPct = (int)Math.Round(curVol * 100.0);
                        int nextPct = curPct + deltaPercent;
                        if (nextPct < 0) nextPct = 0;
                        if (nextPct > 100) nextPct = 100;

                        float nextVol = nextPct / 100.0f;
                        if (deltaPercent > 0 && curMute)
                        {
                            simpleVol.SetMute(false, ref eventContext);
                            curMute = false;
                        }

                        simpleVol.SetMasterVolume(nextVol, ref eventContext);

                        updatedVolumes.Add(nextVol);
                        isMuted = curMute;
                        matchedAny = true;
                    }
                    catch
                    {
                    }
                    finally
                    {
                        ReleaseComObject(simpleVol);
                        ReleaseComObject(control2);
                        ReleaseComObject(control);
                    }
                }

                if (matchedAny && updatedVolumes.Count > 0)
                {
                    newVolume = updatedVolumes[0];
                }
            }
            catch
            {
            }
            finally
            {
                ReleaseComObject(sessionEnum);
                ReleaseComObject(mgr);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }

            return matchedAny;
        }

        public bool GetMasterVolume(out float volume, out bool isMuted)
        {
            volume = 0f;
            isMuted = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object epObj = null;
            IAudioEndpointVolume epVol = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) != 0 || epObj == null)
                {
                    return false;
                }

                epVol = (IAudioEndpointVolume)epObj;
                if (epVol.GetMasterVolumeLevelScalar(out volume) != 0)
                {
                    return false;
                }
                epVol.GetMute(out isMuted);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseComObject(epVol);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }
        }

        public bool AdjustMasterVolume(int deltaPercent, out float newVolume, out bool isMuted)
        {
            newVolume = 0f;
            isMuted = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object epObj = null;
            IAudioEndpointVolume epVol = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) != 0 || epObj == null)
                {
                    return false;
                }

                epVol = (IAudioEndpointVolume)epObj;
                float curVol;
                bool curMute;
                if (epVol.GetMasterVolumeLevelScalar(out curVol) != 0)
                {
                    return false;
                }
                epVol.GetMute(out curMute);

                int curPct = (int)Math.Round(curVol * 100.0);
                int nextPct = curPct + deltaPercent;
                if (nextPct < 0) nextPct = 0;
                if (nextPct > 100) nextPct = 100;

                float nextVol = nextPct / 100.0f;
                Guid eventContext = Guid.Empty;
                if (deltaPercent > 0 && curMute)
                {
                    epVol.SetMute(false, ref eventContext);
                    curMute = false;
                }

                epVol.SetMasterVolumeLevelScalar(nextVol, ref eventContext);
                newVolume = nextVol;
                isMuted = curMute;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseComObject(epVol);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }
        }

        public bool GetSessionsVolume(
            HashSet<uint> targetPids,
            HashSet<string> targetExePaths,
            HashSet<string> targetProcessNames,
            out float volume,
            out bool isMuted)
        {
            volume = 0f;
            isMuted = false;

            List<AudioSessionInfo> sessions = ListSessions();
            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionInfo s = sessions[i];
                if (SessionMatches(s, targetPids, targetExePaths, targetProcessNames))
                {
                    volume = s.Volume;
                    isMuted = s.IsMuted;
                    return true;
                }
            }
            return false;
        }

        public bool SetSessionsVolume(
            HashSet<uint> targetPids,
            HashSet<string> targetExePaths,
            HashSet<string> targetProcessNames,
            int targetPercent,
            out bool isMuted)
        {
            isMuted = false;
            bool matchedAny = false;
            if (targetPercent < 0) targetPercent = 0;
            if (targetPercent > 100) targetPercent = 100;
            float nextVol = targetPercent / 100.0f;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object mgrObj = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator sessionEnum = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioSessionManager2;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                {
                    return false;
                }

                mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null)
                {
                    return false;
                }

                int count;
                if (sessionEnum.GetCount(out count) != 0)
                {
                    return false;
                }

                Guid eventContext = Guid.Empty;
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl control = null;
                    IAudioSessionControl2 control2 = null;
                    ISimpleAudioVolume simpleVol = null;

                    try
                    {
                        if (sessionEnum.GetSession(i, out control) != 0 || control == null) continue;
                        int state;
                        if (control.GetState(out state) != 0 || state == AudioSessionStateExpired) continue;
                        control2 = control as IAudioSessionControl2;
                        if (control2 == null || control2.IsSystemSoundsSession() == 0) continue;

                        uint pid = 0;
                        control2.GetProcessId(out pid);
                        if (pid == 0) continue;

                        if (!PidMatches(pid, targetPids, targetExePaths, targetProcessNames)) continue;

                        simpleVol = control as ISimpleAudioVolume;
                        if (simpleVol == null) continue;

                        bool curMute;
                        simpleVol.GetMute(out curMute);
                        if (targetPercent > 0 && curMute)
                        {
                            simpleVol.SetMute(false, ref eventContext);
                            curMute = false;
                        }
                        simpleVol.SetMasterVolume(nextVol, ref eventContext);
                        isMuted = curMute;
                        matchedAny = true;
                    }
                    catch
                    {
                    }
                    finally
                    {
                        ReleaseComObject(simpleVol);
                        ReleaseComObject(control2);
                        ReleaseComObject(control);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                ReleaseComObject(sessionEnum);
                ReleaseComObject(mgr);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }

            return matchedAny;
        }

        public bool ToggleSessionsMute(
            HashSet<uint> targetPids,
            HashSet<string> targetExePaths,
            HashSet<string> targetProcessNames,
            out float volume,
            out bool newMuted)
        {
            volume = 0f;
            newMuted = false;
            bool matchedAny = false;
            bool decidedMute = false;
            bool muteValue = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object mgrObj = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator sessionEnum = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioSessionManager2;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                {
                    return false;
                }

                mgr = (IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null)
                {
                    return false;
                }

                int count;
                if (sessionEnum.GetCount(out count) != 0)
                {
                    return false;
                }

                Guid eventContext = Guid.Empty;
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl control = null;
                    IAudioSessionControl2 control2 = null;
                    ISimpleAudioVolume simpleVol = null;

                    try
                    {
                        if (sessionEnum.GetSession(i, out control) != 0 || control == null) continue;
                        int state;
                        if (control.GetState(out state) != 0 || state == AudioSessionStateExpired) continue;
                        control2 = control as IAudioSessionControl2;
                        if (control2 == null || control2.IsSystemSoundsSession() == 0) continue;

                        uint pid = 0;
                        control2.GetProcessId(out pid);
                        if (pid == 0) continue;

                        if (!PidMatches(pid, targetPids, targetExePaths, targetProcessNames)) continue;

                        simpleVol = control as ISimpleAudioVolume;
                        if (simpleVol == null) continue;

                        float curVol;
                        bool curMute;
                        simpleVol.GetMasterVolume(out curVol);
                        simpleVol.GetMute(out curMute);

                        if (!decidedMute)
                        {
                            muteValue = !curMute;
                            decidedMute = true;
                            volume = curVol;
                        }

                        simpleVol.SetMute(muteValue, ref eventContext);
                        newMuted = muteValue;
                        matchedAny = true;
                    }
                    catch
                    {
                    }
                    finally
                    {
                        ReleaseComObject(simpleVol);
                        ReleaseComObject(control2);
                        ReleaseComObject(control);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                ReleaseComObject(sessionEnum);
                ReleaseComObject(mgr);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }

            return matchedAny;
        }

        public bool SetMasterVolume(int targetPercent, out bool isMuted)
        {
            isMuted = false;
            if (targetPercent < 0) targetPercent = 0;
            if (targetPercent > 100) targetPercent = 100;
            float nextVol = targetPercent / 100.0f;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object epObj = null;
            IAudioEndpointVolume epVol = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) != 0 || epObj == null)
                {
                    return false;
                }

                epVol = (IAudioEndpointVolume)epObj;
                bool curMute;
                epVol.GetMute(out curMute);
                Guid eventContext = Guid.Empty;
                if (targetPercent > 0 && curMute)
                {
                    epVol.SetMute(false, ref eventContext);
                    curMute = false;
                }
                epVol.SetMasterVolumeLevelScalar(nextVol, ref eventContext);
                isMuted = curMute;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseComObject(epVol);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }
        }

        public bool ToggleMasterMute(out float volume, out bool newMuted)
        {
            volume = 0f;
            newMuted = false;

            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            object epObj = null;
            IAudioEndpointVolume epVol = null;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
                if (enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device) != 0 || device == null)
                {
                    return false;
                }

                Guid iid = IID_IAudioEndpointVolume;
                if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out epObj) != 0 || epObj == null)
                {
                    return false;
                }

                epVol = (IAudioEndpointVolume)epObj;
                bool curMute;
                epVol.GetMasterVolumeLevelScalar(out volume);
                epVol.GetMute(out curMute);
                newMuted = !curMute;
                Guid eventContext = Guid.Empty;
                epVol.SetMute(newMuted, ref eventContext);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseComObject(epVol);
                ReleaseComObject(device);
                ReleaseComObject(enumerator);
            }
        }

        private static bool SessionMatches(
            AudioSessionInfo s,
            HashSet<uint> targetPids,
            HashSet<string> targetExePaths,
            HashSet<string> targetProcessNames)
        {
            if (targetPids != null && targetPids.Contains(s.ProcessId))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(s.ExecutablePath) && targetExePaths != null && targetExePaths.Contains(s.ExecutablePath))
            {
                if (targetPids != null && s.ProcessId != 0) targetPids.Add(s.ProcessId);
                return true;
            }
            if (!string.IsNullOrEmpty(s.ProcessName) && targetProcessNames != null && targetProcessNames.Contains(s.ProcessName))
            {
                if (targetPids != null && s.ProcessId != 0) targetPids.Add(s.ProcessId);
                return true;
            }
            return false;
        }

        private static bool PidMatches(
            uint pid,
            HashSet<uint> targetPids,
            HashSet<string> targetExePaths,
            HashSet<string> targetProcessNames)
        {
            if (targetPids != null && targetPids.Contains(pid))
            {
                return true;
            }
            if ((targetExePaths != null && targetExePaths.Count > 0) || (targetProcessNames != null && targetProcessNames.Count > 0))
            {
                string exePath = ProcessUtils.GetExecutablePath(pid);
                if (!string.IsNullOrEmpty(exePath) && targetExePaths != null && targetExePaths.Contains(exePath))
                {
                    return true;
                }
                string procName = ProcessUtils.GetProcessNameSafe(pid, exePath);
                if (!string.IsNullOrEmpty(procName) && targetProcessNames != null && targetProcessNames.Contains(procName))
                {
                    return true;
                }
            }
            return false;
        }

        public static AudioSessionInfo PickBestActiveSession(List<AudioSessionInfo> sessions)
        {
            return PickBestActiveSession(sessions, 0, string.Empty, string.Empty);
        }

        public static AudioSessionInfo PickBestActiveSession(
            List<AudioSessionInfo> sessions,
            uint foregroundPid,
            string foregroundExePath,
            string foregroundProcName)
        {
            if (sessions == null || sessions.Count == 0)
            {
                return null;
            }

            AudioSessionInfo fgMatch = null;
            AudioSessionInfo bestPeak = null;
            AudioSessionInfo firstActive = null;

            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionInfo s = sessions[i];
                bool isIgnored = string.Equals(s.ProcessName, "wallpaper64", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(s.ProcessName, "wallpaper32", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(s.ProcessName, "Glass Dock", StringComparison.OrdinalIgnoreCase);

                if (isIgnored)
                {
                    continue;
                }

                // Priority 1: Active foreground window's app (even if temporarily silent, e.g. Deadlock in menu)
                if (fgMatch == null && (foregroundPid != 0 || !string.IsNullOrEmpty(foregroundExePath) || !string.IsNullOrEmpty(foregroundProcName)))
                {
                    if ((foregroundPid != 0 && s.ProcessId == foregroundPid) ||
                        (!string.IsNullOrEmpty(foregroundExePath) && string.Equals(s.ExecutablePath, foregroundExePath, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(foregroundProcName) && string.Equals(s.ProcessName, foregroundProcName, StringComparison.OrdinalIgnoreCase)))
                    {
                        fgMatch = s;
                    }
                }

                if (s.State == 1 && firstActive == null)
                {
                    firstActive = s;
                }
                if (s.PeakLevel > 0.0001f)
                {
                    if (bestPeak == null || s.PeakLevel > bestPeak.PeakLevel)
                    {
                        bestPeak = s;
                    }
                }
            }

            if (fgMatch != null) return fgMatch;
            if (bestPeak != null) return bestPeak;
            if (firstActive != null) return firstActive;
            return null;
        }

        private static void ReleaseComObject(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try
                {
                    Marshal.FinalReleaseComObject(obj);
                }
                catch
                {
                }
            }
        }

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator
        {
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);

            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

            [PreserveSig]
            int RegisterEndpointNotificationCallback(IntPtr client);

            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);

            [PreserveSig]
            int OpenPropertyStore(int stgmAccess, out IntPtr properties);

            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

            [PreserveSig]
            int GetState(out int state);
        }

        [ComImport]
        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            // IAudioSessionManager methods first
            [PreserveSig]
            int GetAudioSessionControl(ref Guid audioSessionGuid, uint streamFlags, out IAudioSessionControl sessionControl);

            [PreserveSig]
            int GetSimpleAudioVolume(ref Guid audioSessionGuid, uint streamFlags, out ISimpleAudioVolume audioVolume);

            // IAudioSessionManager2 methods
            [PreserveSig]
            int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);

            [PreserveSig]
            int RegisterSessionNotification(IntPtr sessionNotification);

            [PreserveSig]
            int UnregisterSessionNotification(IntPtr sessionNotification);

            [PreserveSig]
            int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);

            [PreserveSig]
            int UnregisterDuckNotification(IntPtr duckNotification);
        }

        [ComImport]
        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig]
            int GetCount(out int sessionCount);

            [PreserveSig]
            int GetSession(int sessionCount, out IAudioSessionControl session);
        }

        [ComImport]
        [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl
        {
            [PreserveSig]
            int GetState(out int state);

            [PreserveSig]
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);

            [PreserveSig]
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

            [PreserveSig]
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);

            [PreserveSig]
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

            [PreserveSig]
            int GetGroupingParam(out Guid groupingId);

            [PreserveSig]
            int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);

            [PreserveSig]
            int RegisterAudioSessionNotification(IntPtr newNotifications);

            [PreserveSig]
            int UnregisterAudioSessionNotification(IntPtr newNotifications);
        }

        [ComImport]
        [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            // Redeclared IAudioSessionControl methods in exact vtable order
            [PreserveSig]
            int GetState(out int state);

            [PreserveSig]
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);

            [PreserveSig]
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

            [PreserveSig]
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);

            [PreserveSig]
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);

            [PreserveSig]
            int GetGroupingParam(out Guid groupingId);

            [PreserveSig]
            int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);

            [PreserveSig]
            int RegisterAudioSessionNotification(IntPtr newNotifications);

            [PreserveSig]
            int UnregisterAudioSessionNotification(IntPtr newNotifications);

            // IAudioSessionControl2 methods
            [PreserveSig]
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);

            [PreserveSig]
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string retVal);

            [PreserveSig]
            int GetProcessId(out uint retVal);

            [PreserveSig]
            int IsSystemSoundsSession();

            [PreserveSig]
            int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

        [ComImport]
        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig]
            int SetMasterVolume(float level, ref Guid eventContext);

            [PreserveSig]
            int GetMasterVolume(out float level);

            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, ref Guid eventContext);

            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);
        }

        [ComImport]
        [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig]
            int GetPeakValue(out float pfPeak);

            [PreserveSig]
            int GetMeteringChannelCount(out uint pnChannelCount);

            [PreserveSig]
            int GetChannelsPeakValues(uint u32ChannelCount, IntPtr afPeakValues);

            [PreserveSig]
            int QueryHardwareSupport(out uint pdwHardwareSupportMask);
        }

        [ComImport]
        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig]
            int RegisterControlChangeNotify(IntPtr notify);

            [PreserveSig]
            int UnregisterControlChangeNotify(IntPtr notify);

            [PreserveSig]
            int GetChannelCount(out int channelCount);

            [PreserveSig]
            int SetMasterVolumeLevel(float levelDB, ref Guid eventContext);

            [PreserveSig]
            int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);

            [PreserveSig]
            int GetMasterVolumeLevel(out float levelDB);

            [PreserveSig]
            int GetMasterVolumeLevelScalar(out float level);

            [PreserveSig]
            int SetChannelVolumeLevel(uint channelNumber, float levelDB, ref Guid eventContext);

            [PreserveSig]
            int SetChannelVolumeLevelScalar(uint channelNumber, float level, ref Guid eventContext);

            [PreserveSig]
            int GetChannelVolumeLevel(uint channelNumber, out float levelDB);

            [PreserveSig]
            int GetChannelVolumeLevelScalar(uint channelNumber, out float level);

            [PreserveSig]
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, ref Guid eventContext);

            [PreserveSig]
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);

            [PreserveSig]
            int GetVolumeStepInfo(out uint step, out uint stepCount);

            [PreserveSig]
            int VolumeStepUp(ref Guid eventContext);

            [PreserveSig]
            int VolumeStepDown(ref Guid eventContext);

            [PreserveSig]
            int QueryHardwareSupport(out uint hardwareSupportMask);

            [PreserveSig]
            int GetVolumeRange(out float volumeMinDB, out float volumeMaxDB, out float volumeIncrementDB);
        }
    }
}
