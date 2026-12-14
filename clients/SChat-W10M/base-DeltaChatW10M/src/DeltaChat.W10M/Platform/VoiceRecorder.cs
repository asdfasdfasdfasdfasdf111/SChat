// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// Records a voice message with the microphone (MediaCapture, audio only) to an AAC/M4A
// file, which Delta Chat and other clients play. Needs the microphone capability, which
// the manifest declares.
using System;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage;
using Windows.Storage.Streams;

namespace DeltaChat.W10M.Platform
{
    public sealed class VoiceRecording
    {
        public byte[] Data;
        public int DurationMs;
        public string FileName = "voice_message.m4a";
        public string Mime = "audio/mp4";
    }

    public sealed class VoiceRecorder : IDisposable
    {
        MediaCapture capture;
        StorageFile file;
        DateTime start;

        public bool IsRecording { get { return capture != null; } }
        public TimeSpan Elapsed { get { return capture == null ? TimeSpan.Zero : DateTime.UtcNow - start; } }

        // Throws UnauthorizedAccessException when the microphone permission is refused.
        public async Task StartAsync()
        {
            capture = new MediaCapture();
            var settings = new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Audio };
            await capture.InitializeAsync(settings);
            file = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("voice.m4a", CreationCollisionOption.GenerateUniqueName);
            await capture.StartRecordToStorageFileAsync(MediaEncodingProfile.CreateM4a(AudioEncodingQuality.Medium), file);
            start = DateTime.UtcNow;
        }

        // Stops and returns the recording. Null when it was too short to be a message.
        public async Task<VoiceRecording> StopAsync()
        {
            if (capture == null) return null;
            int ms = (int)Elapsed.TotalMilliseconds;
            try { await capture.StopRecordAsync(); } catch (Exception) { }
            capture.Dispose();
            capture = null;
            VoiceRecording result = null;
            try
            {
                if (file != null && ms >= 700)
                {
                    IBuffer buffer = await FileIO.ReadBufferAsync(file);
                    result = new VoiceRecording { Data = buffer.ToArray(), DurationMs = ms };
                }
            }
            catch (Exception) { }
            await CleanupFileAsync();
            return result;
        }

        public async void Cancel()
        {
            if (capture != null)
            {
                try { await capture.StopRecordAsync(); } catch (Exception) { }
                try { capture.Dispose(); } catch (Exception) { }
                capture = null;
            }
            await CleanupFileAsync();
        }

        async Task CleanupFileAsync()
        {
            if (file != null)
            {
                try { await file.DeleteAsync(); } catch (Exception) { }
                file = null;
            }
        }

        public void Dispose() { Cancel(); }
    }
}
