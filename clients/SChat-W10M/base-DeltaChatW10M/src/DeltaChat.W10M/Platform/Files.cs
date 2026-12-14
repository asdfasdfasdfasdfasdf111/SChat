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

// Attachments in and out: picking a file to send, opening or saving a received one. Files
// come and go through the pickers, which grant access to the single file chosen.
using System;
using System.Threading.Tasks;
using DeltaChat.Core.Model;
using Windows.Media.Capture;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;

namespace DeltaChat.W10M.Platform
{
    public static class Files
    {
        /// <summary>Lets the user pick a file; returns a message ready for SendMsg, or null.</summary>
        public static async Task<Msg> PickAttachmentAsync(bool imagesOnly)
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = imagesOnly ? PickerLocationId.PicturesLibrary : PickerLocationId.DocumentsLibrary };
            if (imagesOnly)
            {
                picker.ViewMode = PickerViewMode.Thumbnail;
                picker.FileTypeFilter.Add(".jpg");
                picker.FileTypeFilter.Add(".jpeg");
                picker.FileTypeFilter.Add(".png");
                picker.FileTypeFilter.Add(".gif");
            }
            else picker.FileTypeFilter.Add("*");

            StorageFile file = await picker.PickSingleFileAsync();
            if (file == null) return null;
            IBuffer buffer = await FileIO.ReadBufferAsync(file);
            byte[] data = buffer.ToArray();
            if (data.Length > 25 * 1024 * 1024) throw new InvalidOperationException(Strings.Get("FileTooLarge"));
            string blob = Session.Context.SaveBlob(file.Name, data);
            return new Msg
            {
                File = blob,
                FileName = file.Name,
                FileMime = string.IsNullOrEmpty(file.ContentType) ? "application/octet-stream" : file.ContentType,
                FileBytes = data.Length,
            };
        }

        /// <summary>Takes a photo with the built-in camera UI; a message ready for SendMsg, or null.</summary>
        public static async Task<Msg> CaptureFromCameraAsync()
        {
            var ui = new CameraCaptureUI();
            ui.PhotoSettings.Format = CameraCaptureUIPhotoFormat.Jpeg;
            ui.PhotoSettings.AllowCropping = false;
            StorageFile file = await ui.CaptureFileAsync(CameraCaptureUIMode.Photo);
            if (file == null) return null;
            IBuffer buffer = await FileIO.ReadBufferAsync(file);
            byte[] data = buffer.ToArray();
            try { await file.DeleteAsync(); } catch (Exception) { }
            string name = "photo_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg";
            string blob = Session.Context.SaveBlob(name, data);
            return new Msg { File = blob, FileName = name, FileMime = "image/jpeg", FileBytes = data.Length, ViewType = ViewType.Image };
        }

        /// <summary>Opens a received file with whatever handles its type.</summary>
        public static async Task OpenAsync(Msg m)
        {
            if (m == null || !m.HasFile) return;
            try
            {
                StorageFile file = await StorageFile.GetFileFromPathAsync(Session.Context.BlobPath(m.File));
                await Launcher.LaunchFileAsync(file);
            }
            catch (Exception) { }
        }

        /// <summary>Save as: the system picker, which is what grants the write.</summary>
        public static async Task SaveAsAsync(Msg m)
        {
            if (m == null || !m.HasFile) return;
            try
            {
                string name = m.FileName ?? m.File;
                string ext = System.IO.Path.GetExtension(name);
                if (string.IsNullOrEmpty(ext)) ext = ".bin";
                var picker = new FileSavePicker { SuggestedFileName = name, SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeChoices.Add(ext.TrimStart('.').ToUpperInvariant(), new[] { ext });
                StorageFile target = await picker.PickSaveFileAsync();
                if (target == null) return;
                byte[] data = System.IO.File.ReadAllBytes(Session.Context.BlobPath(m.File));
                await FileIO.WriteBytesAsync(target, data);
            }
            catch (Exception) { }
        }

        static byte[] ToArray(this IBuffer buffer)
        {
            var reader = DataReader.FromBuffer(buffer);
            byte[] data = new byte[buffer.Length];
            reader.ReadBytes(data);
            return data;
        }
    }
}
