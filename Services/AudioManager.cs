using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CouchBratan.Core;
using CouchBratan.Native;

namespace CouchBratan.Services
{
    public class AudioDevice
    {
        public string Id = "";
        public string Name = "";
        public override string ToString() => Name;
    }

    public static class AudioManager
    {
        private static Guid _ctx = Guid.Empty;

        private static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

        private static string NameOf(IMMDevice dev)
        {
            try
            {
                if (dev.OpenPropertyStore(0, out var store) != 0) return "";
                var key = AudioNativeHelpers.PKEY_Device_FriendlyName;
                if (store.GetValue(ref key, out var pv) != 0) return "";
                string s = pv.vt == 31 ? Marshal.PtrToStringUni(pv.pointerValue) : "";
                AudioNativeHelpers.PropVariantClear(ref pv);
                Marshal.ReleaseComObject(store);
                return s ?? "";
            }
            catch { return ""; }
        }

        public static List<AudioDevice> GetOutputs()
        {
            var list = new List<AudioDevice>();
            try
            {
                var en = Enumerator();
                if (en.EnumAudioEndpoints(EDataFlow.eRender, AudioNativeHelpers.DEVICE_STATE_ACTIVE, out var col) != 0) return list;
                col.GetCount(out var n);
                for (uint i = 0; i < n; i++)
                {
                    if (col.Item(i, out var dev) != 0) continue;
                    dev.GetId(out var id);
                    list.Add(new AudioDevice { Id = id, Name = NameOf(dev) });
                    Marshal.ReleaseComObject(dev);
                }
                Marshal.ReleaseComObject(col);
                Marshal.ReleaseComObject(en);
            }
            catch (Exception ex) { Log.Error("Список аудиоустройств", ex); }
            return list;
        }

        public static AudioDevice GetDefault(bool communications = false)
        {
            try
            {
                var en = Enumerator();
                if (en.GetDefaultAudioEndpoint(EDataFlow.eRender, communications ? ERole.eCommunications : ERole.eMultimedia, out var dev) != 0) return null;
                dev.GetId(out var id);
                var d = new AudioDevice { Id = id, Name = NameOf(dev) };
                Marshal.ReleaseComObject(dev);
                Marshal.ReleaseComObject(en);
                return d;
            }
            catch (Exception ex) { Log.Error("Аудио по умолчанию", ex); return null; }
        }

        public static bool SetDefault(string id, bool includeCommunications)
        {
            if (string.IsNullOrEmpty(id)) return false;
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigClient();
                int r1 = pc.SetDefaultEndpoint(id, ERole.eConsole);
                int r2 = pc.SetDefaultEndpoint(id, ERole.eMultimedia);
                if (includeCommunications) pc.SetDefaultEndpoint(id, ERole.eCommunications);
                Marshal.ReleaseComObject(pc);
                Log.Info($"Аудио по умолчанию → {id} ({(r1 == 0 && r2 == 0 ? "ок" : "ошибка")})");
                return r1 == 0 && r2 == 0;
            }
            catch (Exception ex) { Log.Error("Смена аудиоустройства", ex); return false; }
        }

        public static bool SetCommunicationsDefault(string id)
        {
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigClient();
                int r = pc.SetDefaultEndpoint(id, ERole.eCommunications);
                Marshal.ReleaseComObject(pc);
                return r == 0;
            }
            catch { return false; }
        }

        private static IAudioEndpointVolume DefaultVolume()
        {
            var en = Enumerator();
            if (en.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var dev) != 0) return null;
            var iid = AudioNativeHelpers.IID_IAudioEndpointVolume;
            dev.Activate(ref iid, AudioNativeHelpers.CLSCTX_ALL, IntPtr.Zero, out var o);
            Marshal.ReleaseComObject(dev);
            Marshal.ReleaseComObject(en);
            return o as IAudioEndpointVolume;
        }

        /// <summary>Громкость 0–100, или -1 если недоступно.</summary>
        public static int GetVolume()
        {
            try
            {
                var v = DefaultVolume();
                if (v == null) return -1;
                v.GetMasterVolumeLevelScalar(out var f);
                Marshal.ReleaseComObject(v);
                return (int)Math.Round(f * 100);
            }
            catch { return -1; }
        }

        public static void SetVolume(int percent)
        {
            try
            {
                var v = DefaultVolume();
                if (v == null) return;
                v.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref _ctx);
                if (percent > 0) v.SetMute(false, ref _ctx);
                Marshal.ReleaseComObject(v);
            }
            catch (Exception ex) { Log.Error("Громкость", ex); }
        }

        public static bool GetMute()
        {
            try
            {
                var v = DefaultVolume();
                if (v == null) return false;
                v.GetMute(out var m);
                Marshal.ReleaseComObject(v);
                return m;
            }
            catch { return false; }
        }

        public static void SetMute(bool mute)
        {
            try
            {
                var v = DefaultVolume();
                if (v == null) return;
                v.SetMute(mute, ref _ctx);
                Marshal.ReleaseComObject(v);
            }
            catch { }
        }
    }
}
