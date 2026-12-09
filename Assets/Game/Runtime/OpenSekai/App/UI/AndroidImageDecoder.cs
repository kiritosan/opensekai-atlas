using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using Unity.Collections;
#endif

namespace OpenSekai.App.UI
{
    /// <summary>
    /// Decodes an image file on a worker thread through Android's <c>BitmapFactory</c>. Both
    /// <see cref="ImageConversion.LoadImage(Texture2D, byte[])"/> and <c>UnityWebRequestTexture</c> also upload the
    /// image to the GPU, which cost 16–70 ms of a phone's render for a 740 px cover whose pixels only the CPU reads.
    /// Outside an Android player, and for any file Android cannot read, it reports no image.
    /// </summary>
    internal static class AndroidImageDecoder
    {
        // Two at a time, so a page of covers does not take every core from the main and render threads.
        private static readonly SemaphoreSlim _slots = new SemaphoreSlim(2);

        internal static bool IsAvailable =>
#if UNITY_ANDROID && !UNITY_EDITOR
            true;
#else
            false;
#endif

        /// <summary>The image with its rows bottom first, as <see cref="Texture2D.GetPixels32()"/> returns them.</summary>
        internal static async UniTask<(bool Decoded, PixelImage Image)> DecodeAsync(
            string path, CancellationToken cancellationToken)
        {
            if (!IsAvailable) return (false, default);
            await _slots.WaitAsync(cancellationToken);
            try
            {
                return await UniTask.RunOnThreadPool(() => Decode(path), cancellationToken: cancellationToken);
            }
            finally
            {
                _slots.Release();
            }
        }

        private static (bool, PixelImage) Decode(string path)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            PixelImage image = default;
            bool decoded = false;
            try
            {
                AndroidJNI.InvokeAttached(() => decoded = DecodeAttached(path, out image));
            }
            catch (Exception)
            {
                decoded = false;
            }

            return (decoded, image);
#else
            return (false, default);
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static bool DecodeAttached(string path, out PixelImage image)
        {
            image = default;
            using var options = new AndroidJavaObject("android.graphics.BitmapFactory$Options");
            using var configs = new AndroidJavaClass("android.graphics.Bitmap$Config");
            using AndroidJavaObject argb = configs.GetStatic<AndroidJavaObject>("ARGB_8888");
            options.Set("inPreferredConfig", argb);
            // Straight alpha, as GetPixels32 gives; a JPEG has none either way.
            options.Set("inPremultiplied", false);

            using var factory = new AndroidJavaClass("android.graphics.BitmapFactory");
            // The size first, without pixels: a file whose image is too large is refused before Android allocates it.
            options.Set("inJustDecodeBounds", true);
            using (factory.CallStatic<AndroidJavaObject>("decodeFile", path, options))
            {
            }

            if (!ImageBounds.Fits(options.Get<int>("outWidth"), options.Get<int>("outHeight"))) return false;
            options.Set("inJustDecodeBounds", false);
            using AndroidJavaObject bitmap = factory.CallStatic<AndroidJavaObject>("decodeFile", path, options);
            if (bitmap == null) return false;
            try
            {
                int width = bitmap.Call<int>("getWidth");
                int height = bitmap.Call<int>("getHeight");
                if (width <= 8 || height <= 8 || !ImageBounds.Fits(width, height)) return false;

                // ARGB_8888 is laid out as R, G, B, A bytes, top row first. The bounds keep this well inside an int.
                using var bytes = new NativeArray<byte>(
                    checked(width * height * 4), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                if (!CopyPixels(bitmap, bytes)) return false;

                Color32[] pixels = PixelArrays.Rent(width * height);
                for (int y = 0; y < height; y++)
                {
                    int source = (height - 1 - y) * width * 4;
                    int target = y * width;
                    for (int x = 0; x < width; x++, source += 4)
                    {
                        pixels[target + x] = new Color32(bytes[source], bytes[source + 1], bytes[source + 2], bytes[source + 3]);
                    }
                }

                image = new PixelImage(pixels, width, height);
                return true;
            }
            finally
            {
                bitmap.Call("recycle");
            }
        }

        private static bool CopyPixels(AndroidJavaObject bitmap, NativeArray<byte> bytes)
        {
            IntPtr buffer = AndroidJNI.NewDirectByteBuffer(bytes);
            try
            {
                IntPtr method = AndroidJNI.GetMethodID(bitmap.GetRawClass(), "copyPixelsToBuffer", "(Ljava/nio/Buffer;)V");
                AndroidJNI.CallVoidMethod(bitmap.GetRawObject(), method, new[] { new jvalue { l = buffer } });
                IntPtr thrown = AndroidJNI.ExceptionOccurred();
                if (thrown == IntPtr.Zero) return true;
                AndroidJNI.ExceptionClear();
                AndroidJNI.DeleteLocalRef(thrown);
                return false;
            }
            finally
            {
                AndroidJNI.DeleteLocalRef(buffer);
            }
        }
#endif
    }
}
