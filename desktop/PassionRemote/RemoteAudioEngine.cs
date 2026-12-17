using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace PassionRemote
{
    /// <summary>
    /// Fast, packet-independent Stereo IMA-ADPCM codec (~4:1 compression).
    /// Each encoded packet carries its own L/R predictor & step index so dropped network packets never corrupt subsequent audio.
    /// </summary>
    internal static class ImaAdpcmCodec
    {
        public const int TargetSampleRate = 24000;
        public const int TargetChannels = 2;
        public const byte CodecImaAdpcm = 1;

        private static readonly int[] IndexTable = new int[]
        {
            -1, -1, -1, -1, 2, 4, 6, 8,
            -1, -1, -1, -1, 2, 4, 6, 8
        };

        private static readonly int[] StepTable = new int[]
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
            19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
            50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
            130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
            337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
            876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
            2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
            5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        private static byte EncodeSample(short sample, ref int predictor, ref int index)
        {
            int step = StepTable[index];
            int diff = sample - predictor;
            int sign = 0;
            if (diff < 0)
            {
                sign = 8;
                diff = -diff;
            }

            int delta = 0;
            int vpdiff = step >> 3;
            if (diff >= step) { delta |= 4; diff -= step; vpdiff += step; }
            step >>= 1;
            if (diff >= step) { delta |= 2; diff -= step; vpdiff += step; }
            step >>= 1;
            if (diff >= step) { delta |= 1; vpdiff += step; }

            if (sign != 0) predictor -= vpdiff;
            else predictor += vpdiff;

            if (predictor > 32767) predictor = 32767;
            else if (predictor < -32768) predictor = -32768;

            index += IndexTable[delta | sign];
            if (index < 0) index = 0;
            else if (index > 88) index = 88;

            return (byte)(delta | sign);
        }

        private static short DecodeSample(byte nibble, ref int predictor, ref int index)
        {
            int step = StepTable[index];
            int vpdiff = step >> 3;
            if ((nibble & 4) != 0) vpdiff += step;
            if ((nibble & 2) != 0) vpdiff += step >> 1;
            if ((nibble & 1) != 0) vpdiff += step >> 2;

            if ((nibble & 8) != 0) predictor -= vpdiff;
            else predictor += vpdiff;

            if (predictor > 32767) predictor = 32767;
            else if (predictor < -32768) predictor = -32768;

            index += IndexTable[nibble & 0x0F];
            if (index < 0) index = 0;
            else if (index > 88) index = 88;

            return (short)predictor;
        }

        /// <summary>
        /// Encodes interleaved stereo PCM16 samples into an AudioChunk wire payload.
        /// Wire format:
        /// [0..3]  int32 sampleRate
        /// [4]     byte channels (2)
        /// [5]     byte codec (1 = IMA-ADPCM)
        /// [6..7]  int16 predL
        /// [8]     byte indexL
        /// [9..10] int16 predR
        /// [11]    byte indexR
        /// [12..]  packed bytes: low nibble = L, high nibble = R (one byte per stereo frame after the initial frame)
        /// </summary>
        public static byte[] EncodeStereoPacket(short[] pcmStereo, int frameCount, int sampleRate)
        {
            if (pcmStereo == null || frameCount < 1 || pcmStereo.Length < frameCount * 2)
                return null;

            int predL = pcmStereo[0];
            int predR = pcmStereo[1];
            int idxL = 0;
            int idxR = 0;

            int outLen = 12 + (frameCount - 1);
            byte[] dst = new byte[outLen];

            dst[0] = (byte)(sampleRate & 0xFF);
            dst[1] = (byte)((sampleRate >> 8) & 0xFF);
            dst[2] = (byte)((sampleRate >> 16) & 0xFF);
            dst[3] = (byte)((sampleRate >> 24) & 0xFF);
            dst[4] = 2;
            dst[5] = CodecImaAdpcm;

            dst[6] = (byte)(predL & 0xFF);
            dst[7] = (byte)((predL >> 8) & 0xFF);
            dst[8] = (byte)idxL;
            dst[9] = (byte)(predR & 0xFF);
            dst[10] = (byte)((predR >> 8) & 0xFF);
            dst[11] = (byte)idxR;

            for (int f = 1; f < frameCount; f++)
            {
                byte nibL = EncodeSample(pcmStereo[f * 2], ref predL, ref idxL);
                byte nibR = EncodeSample(pcmStereo[f * 2 + 1], ref predR, ref idxR);
                dst[12 + f - 1] = (byte)((nibL & 0x0F) | ((nibR & 0x0F) << 4));
            }
            return dst;
        }

        public static short[] DecodeStereoPacket(byte[] packet, out int sampleRate, out int channels)
        {
            sampleRate = TargetSampleRate;
            channels = TargetChannels;
            if (packet == null || packet.Length < 12) return null;

            sampleRate = BitConverter.ToInt32(packet, 0);
            channels = packet[4];
            byte codec = packet[5];
            if (codec != CodecImaAdpcm || channels != 2 || sampleRate < 8000 || sampleRate > 96000)
                return null;

            int predL = BitConverter.ToInt16(packet, 6);
            int idxL = Math.Max(0, Math.Min(88, (int)packet[8]));
            int predR = BitConverter.ToInt16(packet, 9);
            int idxR = Math.Max(0, Math.Min(88, (int)packet[11]));

            int packedFrames = packet.Length - 12;
            int totalFrames = 1 + packedFrames;
            short[] pcm = new short[totalFrames * 2];
            pcm[0] = (short)predL;
            pcm[1] = (short)predR;

            for (int f = 0; f < packedFrames; f++)
            {
                byte b = packet[12 + f];
                byte nibL = (byte)(b & 0x0F);
                byte nibR = (byte)((b >> 4) & 0x0F);
                pcm[(f + 1) * 2] = DecodeSample(nibL, ref predL, ref idxL);
                pcm[(f + 1) * 2 + 1] = DecodeSample(nibR, ref predR, ref idxR);
            }
            return pcm;
        }
    }

    /// <summary>
    /// Silent Windows Core Audio (WASAPI) System Loopback Capturer.
    /// Captures all desktop playback audio completely silently with zero external DLLs or UI indicators.
    /// </summary>
    internal class WasapiLoopbackCapturer : IDisposable
    {
        private const uint CLSCTX_ALL = 0x17;
        private const int eRender = 0;
        private const int eConsole = 0;
        private const int eMultimedia = 1;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x00000002;
        private const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);

        private static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
        private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00AA00389B71");

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport]
        [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig]
            int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
            [PreserveSig]
            int GetBufferSize(out uint pNumBufferFrames);
            [PreserveSig]
            int GetStreamLatency(out long phnsLatency);
            [PreserveSig]
            int GetCurrentPadding(out uint pNumPaddingFrames);
            [PreserveSig]
            int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig]
            int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig]
            int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            [PreserveSig]
            int Start();
            [PreserveSig]
            int Stop();
            [PreserveSig]
            int Reset();
            [PreserveSig]
            int SetEventHandle(IntPtr eventHandle);
            [PreserveSig]
            int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport]
        [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig]
            int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            [PreserveSig]
            int ReleaseBuffer(uint numFramesRead);
            [PreserveSig]
            int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

        private readonly Action<byte[]> _onEncodedPacket;
        private Thread _thread;
        private volatile bool _running;

        public WasapiLoopbackCapturer(Action<byte[]> onEncodedPacket)
        {
            _onEncodedPacket = onEncodedPacket;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(CaptureLoop) { IsBackground = true, Name = "WasapiLoopback" };
            try { _thread.SetApartmentState(ApartmentState.MTA); } catch { }
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try
            {
                if (_thread != null && _thread.IsAlive && Thread.CurrentThread != _thread)
                    _thread.Join(600);
            }
            catch { }
            _thread = null;
        }

        public void Dispose()
        {
            Stop();
        }

        private void CaptureLoop()
        {
            const int chunkFrames = 960; // 40 ms @ 24,000 Hz stereo
            short[] outAccum = new short[chunkFrames * 2];
            int outPosFrames = 0;

            while (_running)
            {
                IMMDeviceEnumerator enumerator = null;
                IMMDevice device = null;
                IAudioClient audioClient = null;
                IAudioCaptureClient captureClient = null;
                IntPtr mixFmtPtr = IntPtr.Zero;

                try
                {
                    Type enumType = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
                    if (enumType == null) break;
                    enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);

                    int hr = enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device);
                    if (hr != 0 || device == null)
                        hr = enumerator.GetDefaultAudioEndpoint(eRender, eConsole, out device);
                    if (hr != 0 || device == null)
                    {
                        Thread.Sleep(800);
                        continue;
                    }

                    Guid iidAudioClient = IID_IAudioClient;
                    object objClient;
                    hr = device.Activate(ref iidAudioClient, CLSCTX_ALL, IntPtr.Zero, out objClient);
                    if (hr != 0 || objClient == null)
                    {
                        Thread.Sleep(800);
                        continue;
                    }
                    audioClient = (IAudioClient)objClient;

                    hr = audioClient.GetMixFormat(out mixFmtPtr);
                    if (hr != 0 || mixFmtPtr == IntPtr.Zero)
                    {
                        Thread.Sleep(800);
                        continue;
                    }

                    ushort formatTag = (ushort)Marshal.ReadInt16(mixFmtPtr, 0);
                    int srcChannels = (ushort)Marshal.ReadInt16(mixFmtPtr, 2);
                    int srcRate = Marshal.ReadInt32(mixFmtPtr, 4);
                    int bitsPerSample = (ushort)Marshal.ReadInt16(mixFmtPtr, 14);
                    bool isFloat = (formatTag == 3);
                    if (formatTag == 0xFFFE)
                    {
                        byte[] gBytes = new byte[16];
                        Marshal.Copy(IntPtr.Add(mixFmtPtr, 24), gBytes, 0, 16);
                        isFloat = (new Guid(gBytes) == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                    }

                    if (srcChannels < 1 || srcRate < 8000 || (bitsPerSample != 32 && bitsPerSample != 24 && bitsPerSample != 16))
                    {
                        Thread.Sleep(1000);
                        continue;
                    }

                    // 100 ms buffer in 100-ns units
                    long bufferDuration = 1000000;
                    hr = audioClient.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, bufferDuration, 0, mixFmtPtr, IntPtr.Zero);
                    if (hr != 0)
                    {
                        Thread.Sleep(800);
                        continue;
                    }

                    Guid iidCap = IID_IAudioCaptureClient;
                    object objCap;
                    hr = audioClient.GetService(ref iidCap, out objCap);
                    if (hr != 0 || objCap == null)
                    {
                        Thread.Sleep(800);
                        continue;
                    }
                    captureClient = (IAudioCaptureClient)objCap;

                    hr = audioClient.Start();
                    if (hr != 0)
                    {
                        Thread.Sleep(800);
                        continue;
                    }

                    double step = (double)srcRate / ImaAdpcmCodec.TargetSampleRate;
                    double phase = 0.0;
                    int bytesPerSample = bitsPerSample / 8;
                    int frameStride = srcChannels * bytesPerSample;
                    byte[] rawBuf = new byte[65536];
                    float[] srcLeft = new float[16384];
                    float[] srcRight = new float[16384];

                    while (_running)
                    {
                        uint packetFrames = 0;
                        hr = captureClient.GetNextPacketSize(out packetFrames);
                        if (hr == AUDCLNT_E_DEVICE_INVALIDATED || hr < 0) break;

                        if (packetFrames == 0)
                        {
                            Thread.Sleep(12);
                            continue;
                        }

                        while (packetFrames > 0 && _running)
                        {
                            IntPtr dataPtr;
                            uint framesRead;
                            uint flags;
                            ulong devPos, qpcPos;
                            hr = captureClient.GetBuffer(out dataPtr, out framesRead, out flags, out devPos, out qpcPos);
                            if (hr != 0) break;

                            try
                            {
                                bool isSilent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero;
                                if (!isSilent && framesRead > 0)
                                {
                                    int byteCount = (int)framesRead * frameStride;
                                    if (rawBuf.Length < byteCount) rawBuf = new byte[byteCount];
                                    Marshal.Copy(dataPtr, rawBuf, 0, byteCount);

                                    if (srcLeft.Length < (int)framesRead)
                                    {
                                        srcLeft = new float[framesRead];
                                        srcRight = new float[framesRead];
                                    }

                                    // Downmix to stereo float [-1, 1]
                                    bool anyNonZero = false;
                                    for (int i = 0; i < (int)framesRead; i++)
                                    {
                                        int off = i * frameStride;
                                        float l = 0f, r = 0f;
                                        if (isFloat && bitsPerSample == 32)
                                        {
                                            l = BitConverter.ToSingle(rawBuf, off);
                                            r = (srcChannels >= 2) ? BitConverter.ToSingle(rawBuf, off + 4) : l;
                                        }
                                        else if (!isFloat && bitsPerSample == 32)
                                        {
                                            l = BitConverter.ToInt32(rawBuf, off) / 2147483648f;
                                            r = (srcChannels >= 2) ? (BitConverter.ToInt32(rawBuf, off + 4) / 2147483648f) : l;
                                        }
                                        else if (bitsPerSample == 24)
                                        {
                                            int il = (rawBuf[off] | (rawBuf[off + 1] << 8) | (rawBuf[off + 2] << 16));
                                            if ((il & 0x800000) != 0) il |= unchecked((int)0xFF000000);
                                            l = il / 8388608f;
                                            if (srcChannels >= 2)
                                            {
                                                int ir = (rawBuf[off + 3] | (rawBuf[off + 4] << 8) | (rawBuf[off + 5] << 16));
                                                if ((ir & 0x800000) != 0) ir |= unchecked((int)0xFF000000);
                                                r = ir / 8388608f;
                                            }
                                            else r = l;
                                        }
                                        else if (bitsPerSample == 16)
                                        {
                                            l = BitConverter.ToInt16(rawBuf, off) / 32768f;
                                            r = (srcChannels >= 2) ? (BitConverter.ToInt16(rawBuf, off + 2) / 32768f) : l;
                                        }
                                        if (Math.Abs(l) > 0.0004f || Math.Abs(r) > 0.0004f) anyNonZero = true;
                                        srcLeft[i] = l;
                                        srcRight[i] = r;
                                    }

                                    if (anyNonZero)
                                    {
                                        int nFrames = (int)framesRead;
                                        while (phase < nFrames)
                                        {
                                            int idx0 = (int)phase;
                                            int idx1 = Math.Min(idx0 + 1, nFrames - 1);
                                            float frac = (float)(phase - idx0);

                                            float fl = srcLeft[idx0] + (srcLeft[idx1] - srcLeft[idx0]) * frac;
                                            float fr = srcRight[idx0] + (srcRight[idx1] - srcRight[idx0]) * frac;

                                            int sl = (int)(fl * 32767f);
                                            int sr = (int)(fr * 32767f);
                                            if (sl > 32767) sl = 32767; else if (sl < -32768) sl = -32768;
                                            if (sr > 32767) sr = 32767; else if (sr < -32768) sr = -32768;

                                            outAccum[outPosFrames * 2] = (short)sl;
                                            outAccum[outPosFrames * 2 + 1] = (short)sr;
                                            outPosFrames++;

                                            if (outPosFrames >= chunkFrames)
                                            {
                                                byte[] encoded = ImaAdpcmCodec.EncodeStereoPacket(outAccum, chunkFrames, ImaAdpcmCodec.TargetSampleRate);
                                                outPosFrames = 0;
                                                if (encoded != null && _onEncodedPacket != null)
                                                    _onEncodedPacket(encoded);
                                            }
                                            phase += step;
                                        }
                                        phase -= nFrames;
                                    }
                                    else
                                    {
                                        phase = 0.0;
                                        outPosFrames = 0;
                                    }
                                }
                            }
                            finally
                            {
                                captureClient.ReleaseBuffer(framesRead);
                            }

                            hr = captureClient.GetNextPacketSize(out packetFrames);
                            if (hr != 0) break;
                        }
                    }

                    try { audioClient.Stop(); } catch { }
                }
                catch
                {
                    Thread.Sleep(800);
                }
                finally
                {
                    if (mixFmtPtr != IntPtr.Zero) { try { Marshal.FreeCoTaskMem(mixFmtPtr); } catch { } }
                    if (captureClient != null) { try { Marshal.ReleaseComObject(captureClient); } catch { } }
                    if (audioClient != null) { try { Marshal.ReleaseComObject(audioClient); } catch { } }
                    if (device != null) { try { Marshal.ReleaseComObject(device); } catch { } }
                    if (enumerator != null) { try { Marshal.ReleaseComObject(enumerator); } catch { } }
                }

                if (_running) Thread.Sleep(400);
            }
        }
    }

    /// <summary>
    /// Low-latency WinMM WaveOut stereo audio player with per-window volume & mute control.
    /// Zero external dependencies, compatible with x86 & x64 Windows.
    /// </summary>
    internal class WaveOutAudioPlayer : IDisposable
    {
        private const int WAVE_MAPPER = -1;
        private const uint WHDR_DONE = 0x00000001;
        private const uint WHDR_PREPARED = 0x00000002;
        private const int BufferPoolSize = 8;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hwo);

        private class BufferSlot
        {
            public IntPtr HeaderPtr;
            public byte[] Data;
            public GCHandle DataHandle;
            public bool InUse;
        }

        private readonly object _lock = new object();
        private IntPtr _hWaveOut = IntPtr.Zero;
        private int _sampleRate;
        private int _channels;
        private BufferSlot[] _slots;
        private bool _disposed;
        private volatile bool _muted = true;
        private float _volume = 0.85f;

        public bool Muted
        {
            get { return _muted; }
            set { _muted = value; }
        }

        public float Volume
        {
            get { return _volume; }
            set { _volume = Math.Max(0f, Math.Min(1f, value)); }
        }

        private bool EnsureOpened(int sampleRate, int channels)
        {
            if (_disposed) return false;
            if (_hWaveOut != IntPtr.Zero && _sampleRate == sampleRate && _channels == channels)
                return true;

            CloseInternal();

            var wfx = new WAVEFORMATEX
            {
                wFormatTag = 1, // WAVE_FORMAT_PCM
                nChannels = (ushort)channels,
                nSamplesPerSec = (uint)sampleRate,
                wBitsPerSample = 16,
                nBlockAlign = (ushort)(channels * 2),
                nAvgBytesPerSec = (uint)(sampleRate * channels * 2),
                cbSize = 0
            };

            IntPtr hwo;
            int res = waveOutOpen(out hwo, WAVE_MAPPER, ref wfx, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0 || hwo == IntPtr.Zero) return false;

            _hWaveOut = hwo;
            _sampleRate = sampleRate;
            _channels = channels;
            _slots = new BufferSlot[BufferPoolSize];
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            for (int i = 0; i < BufferPoolSize; i++)
            {
                _slots[i] = new BufferSlot { HeaderPtr = Marshal.AllocHGlobal(hdrSize) };
            }
            return true;
        }

        public void FeedEncodedPacket(byte[] packet)
        {
            if (_disposed || _muted || packet == null || packet.Length < 12) return;
            int sr, ch;
            short[] pcm = ImaAdpcmCodec.DecodeStereoPacket(packet, out sr, out ch);
            if (pcm == null || pcm.Length == 0) return;

            float vol = _volume;
            if (vol <= 0.001f) return;

            byte[] bytes = new byte[pcm.Length * 2];
            if (vol < 0.995f)
            {
                for (int i = 0; i < pcm.Length; i++)
                {
                    int v = (int)(pcm[i] * vol);
                    if (v > 32767) v = 32767;
                    else if (v < -32768) v = -32768;
                    bytes[i * 2] = (byte)(v & 0xFF);
                    bytes[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
                }
            }
            else
            {
                Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
            }

            lock (_lock)
            {
                if (_disposed || _muted) return;
                if (!EnsureOpened(sr, ch)) return;

                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                BufferSlot freeSlot = null;

                // Reclaim completed slots first
                for (int i = 0; i < _slots.Length; i++)
                {
                    var slot = _slots[i];
                    if (slot.InUse)
                    {
                        var hdr = (WAVEHDR)Marshal.PtrToStructure(slot.HeaderPtr, typeof(WAVEHDR));
                        if ((hdr.dwFlags & WHDR_DONE) != 0)
                        {
                            waveOutUnprepareHeader(_hWaveOut, slot.HeaderPtr, hdrSize);
                            if (slot.DataHandle.IsAllocated) slot.DataHandle.Free();
                            slot.Data = null;
                            slot.InUse = false;
                        }
                    }
                    if (!slot.InUse && freeSlot == null)
                        freeSlot = slot;
                }

                // If all slots are busy, drop this chunk to keep latency bounded (~320ms max)
                if (freeSlot == null) return;

                freeSlot.Data = bytes;
                freeSlot.DataHandle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                var newHdr = new WAVEHDR
                {
                    lpData = freeSlot.DataHandle.AddrOfPinnedObject(),
                    dwBufferLength = (uint)bytes.Length,
                    dwFlags = 0,
                    dwLoops = 0
                };
                Marshal.StructureToPtr(newHdr, freeSlot.HeaderPtr, false);

                if (waveOutPrepareHeader(_hWaveOut, freeSlot.HeaderPtr, hdrSize) == 0)
                {
                    if (waveOutWrite(_hWaveOut, freeSlot.HeaderPtr, hdrSize) == 0)
                    {
                        freeSlot.InUse = true;
                        return;
                    }
                    waveOutUnprepareHeader(_hWaveOut, freeSlot.HeaderPtr, hdrSize);
                }
                if (freeSlot.DataHandle.IsAllocated) freeSlot.DataHandle.Free();
                freeSlot.Data = null;
            }
        }

        public void ResetPlayback()
        {
            lock (_lock)
            {
                if (_hWaveOut != IntPtr.Zero)
                {
                    try { waveOutReset(_hWaveOut); } catch { }
                }
            }
        }

        private void CloseInternal()
        {
            if (_hWaveOut != IntPtr.Zero)
            {
                int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                try { waveOutReset(_hWaveOut); } catch { }
                if (_slots != null)
                {
                    for (int i = 0; i < _slots.Length; i++)
                    {
                        var s = _slots[i];
                        if (s == null) continue;
                        if (s.InUse)
                        {
                            try { waveOutUnprepareHeader(_hWaveOut, s.HeaderPtr, hdrSize); } catch { }
                            s.InUse = false;
                        }
                        if (s.DataHandle.IsAllocated) { try { s.DataHandle.Free(); } catch { } }
                        if (s.HeaderPtr != IntPtr.Zero) { try { Marshal.FreeHGlobal(s.HeaderPtr); } catch { } s.HeaderPtr = IntPtr.Zero; }
                    }
                    _slots = null;
                }
                try { waveOutClose(_hWaveOut); } catch { }
                _hWaveOut = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                _muted = true;
                CloseInternal();
            }
        }
    }
}
