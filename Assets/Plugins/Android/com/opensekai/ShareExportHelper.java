package com.opensekai;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Intent;
import android.net.Uri;
import android.provider.MediaStore;
import com.unity3d.player.UnityPlayer;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;

public class ShareExportHelper {
    private static final int REQUEST_CODE_SAVE = 2001;
    private static final int REQUEST_CODE_OPEN = 2002;
    private static final int REQUEST_CODE_SONG_PACKAGE = 2003;
    private static final int REQUEST_CODE_RESOURCE_PACK = 2004;
    private static final int REQUEST_CODE_BACKGROUND = 2005;
    public static void SaveAndShare(String sourcePath, String callbackObject, String callbackMethod) {
        pick(REQUEST_CODE_SAVE, sourcePath, callbackObject, callbackMethod, Long.MAX_VALUE);
    }

    public static void OpenFile(String callbackObject, String callbackMethod) {
        pick(REQUEST_CODE_OPEN, null, callbackObject, callbackMethod, Long.MAX_VALUE);
    }

    public static void OpenPlayerBackup(String callbackObject, String callbackMethod, long maxArchiveBytes) {
        pick(REQUEST_CODE_OPEN, null, callbackObject, callbackMethod, maxArchiveBytes);
    }

    public static void OpenSongPackage(String callbackObject, String callbackMethod) {
        pick(REQUEST_CODE_SONG_PACKAGE, null, callbackObject, callbackMethod, Long.MAX_VALUE);
    }

    public static void OpenBackground(String callbackObject, String callbackMethod, long maxBytes) {
        pick(REQUEST_CODE_BACKGROUND, null, callbackObject, callbackMethod, maxBytes);
    }

    public static void OpenResourcePack(String callbackObject, String callbackMethod, long maxZipBytes) {
        pick(REQUEST_CODE_RESOURCE_PACK, null, callbackObject, callbackMethod, maxZipBytes);
    }

    private static Request pending;

    private static class Request {
        final int code;
        final String source, object, method;
        final long limit;

        Request(int code, String source, String object, String method, long limit) {
            this.code = code;
            this.source = source;
            this.object = object;
            this.method = method;
            this.limit = limit;
        }

        void checkCopyActive() throws java.io.IOException {
            synchronized (STATES) {
                if (STATES.get(object) == ABANDONED) throw new java.io.IOException("Document copy abandoned");
            }
        }

        void finish(String result) {
            synchronized (STATES) {
                if ("received".equals(result)) {
                    STATES.put(object, "received");
                } else if (STATES.get(object) == ABANDONED) {
                    // The game stopped waiting: nobody takes this answer, so its copy is not kept either.
                    STATES.remove(object);
                    if (result.startsWith("success:")) new File(result.substring(8)).delete();
                    return;
                } else {
                    // Kept as well as sent: a message to the game can be lost (paused or reloading), and the
                    // game asks for it (X-G1).
                    STATES.put(object, result);
                }
            }
            UnityPlayer.UnitySendMessage(object, method, result);
        }
    }

    /** Marks a receiver the game gave up on; compared by identity. */
    private static final String ABANDONED = new String("abandoned");

    /** Per receiver: "received" while a copy runs, then its answer until the game takes it, or ABANDONED. */
    private static final java.util.HashMap<String, String> STATES = new java.util.HashMap<>();

    /**
     * Where one receiver's pick stands: its answer (taken, so asked once), "received" while its copy runs, or
     * null while the picker has given nothing. The game asks whether or not the messages came (X-G1).
     */
    public static String Poll(String callbackObject) {
        synchronized (STATES) {
            String state = STATES.get(callbackObject);
            if (state == null || state == ABANDONED) return null;
            if ("received".equals(state)) return state;
            STATES.remove(callbackObject);
            return state;
        }
    }

    /**
     * The game stopped waiting for one receiver: a picker that closed without an answer, or a copy past its
     * deadline. A new pick may start; a copy still running deletes what it makes, and an answer not yet taken
     * is dropped with its file.
     */
    public static void Abandon(String callbackObject) {
        synchronized (STATES) {
            String state = STATES.get(callbackObject);
            if ("received".equals(state)) {
                STATES.put(callbackObject, ABANDONED);
            } else {
                STATES.remove(callbackObject);
                if (state != null && state != ABANDONED && state.startsWith("success:")) new File(state.substring(8)).delete();
            }
        }
        Activity activity = UnityPlayer.currentActivity;
        activity.runOnUiThread(() -> {
            if (pending != null && pending.object.equals(callbackObject)) pending = null;
        });
    }

    /** A pick that ended with its answer delivered: forgets it, leaving its file to the game. */
    public static void Forget(String callbackObject) {
        synchronized (STATES) {
            if (STATES.get(callbackObject) != ABANDONED) STATES.remove(callbackObject);
        }
    }

    private static void pick(int code, String source, String object, String method, long limit) {
        Activity activity = UnityPlayer.currentActivity;
        Request request = new Request(code, source, object, method, limit);
        activity.runOnUiThread(() -> {
            if (pending != null) {
                request.finish("error:File picker is busy");
                return;
            }
            pending = request;
            try {
                Intent intent = new Intent(code == REQUEST_CODE_SAVE ? Intent.ACTION_CREATE_DOCUMENT : Intent.ACTION_OPEN_DOCUMENT);
                intent.addCategory(Intent.CATEGORY_OPENABLE);
                // Providers may assign an unknown MIME type to .oskp or a downloaded resource pack (often
                // application/octet-stream). The importer validates the archive contents.
                boolean anyType = code == REQUEST_CODE_SONG_PACKAGE || code == REQUEST_CODE_RESOURCE_PACK;
                if (code == REQUEST_CODE_BACKGROUND) {
                    intent.setType("image/*");
                    intent.putExtra(Intent.EXTRA_MIME_TYPES, new String[] {"image/png", "image/jpeg"});
                } else {
                    intent.setType(anyType ? "*/*" : "application/zip");
                }
                if (source != null) intent.putExtra(Intent.EXTRA_TITLE, new File(source).getName());
                activity.startActivityForResult(intent, code);
            } catch (ActivityNotFoundException e) {
                // The system's file app is disabled or removed; the game says so in its own words.
                pending = null;
                request.finish("unavailable");
            } catch (Exception e) {
                pending = null;
                request.finish("error:" + e.getMessage());
            }
        });
    }

    public static boolean OnActivityResult(int code, int result, Intent data) {
        Request request = pending;
        if (request == null || request.code != code) return false;
        pending = null;
        if (result == Activity.RESULT_CANCELED) {
            request.finish("cancelled");
            return true;
        }
        Uri uri = data == null ? null : data.getData();
        if (result != Activity.RESULT_OK || uri == null) {
            request.finish("error:No document returned");
            return true;
        }
        // Not the answer yet: the copy below can take long. It tells the game a result came, so its
        // watchdog for a picker that closed without one leaves this alone.
        request.finish("received");
        Activity activity = UnityPlayer.currentActivity;
        new Thread(() -> {
            File temporary = null;
            try {
                ContentResolver resolver = activity.getContentResolver();
                if (code == REQUEST_CODE_SAVE) {
                    try (InputStream input = new FileInputStream(request.source);
                         OutputStream output = openForWriting(resolver, uri)) {
                        copy(input, output, request);
                    }
                    request.finish("success");
                } else {
                    temporary = File.createTempFile("opensekai-import-", code == REQUEST_CODE_BACKGROUND ? ".img" : ".zip", activity.getCacheDir());
                    try (InputStream input = resolver.openInputStream(uri);
                         OutputStream output = new FileOutputStream(temporary)) {
                        copy(input, output, request);
                    }
                    request.finish("success:" + temporary.getAbsolutePath());
                }
            } catch (Exception e) {
                if (temporary != null) temporary.delete();
                request.finish("error:" + e.getMessage());
            }
        }, "OpenSekaiDocumentCopy").start();
        return true;
    }

    /**
     * "wt" truncates whatever the document held. Some DocumentsProviders refuse that mode; the document
     * ACTION_CREATE_DOCUMENT just made is empty, so plain "w" writes the same file there.
     */
    private static OutputStream openForWriting(ContentResolver resolver, Uri uri) throws java.io.IOException {
        try {
            return resolver.openOutputStream(uri, "wt");
        } catch (IllegalArgumentException | UnsupportedOperationException | java.io.FileNotFoundException e) {
            return resolver.openOutputStream(uri, "w");
        }
    }

    private static void copy(InputStream input, OutputStream output, Request request) throws java.io.IOException {
        if (input == null || output == null) throw new java.io.IOException("Cannot open document");
        byte[] buffer = new byte[8192];
        long total = 0;
        while (true) {
            if (request.code != REQUEST_CODE_SAVE) request.checkCopyActive();
            int read = input.read(buffer);
            if (read == -1) break;
            total += read;
            if (total > request.limit) throw new java.io.IOException(request.code == REQUEST_CODE_RESOURCE_PACK
                ? "资源包 ZIP 过大。" : "Document exceeds size limit");
            output.write(buffer, 0, read);
        }
    }

    public static void ShareFile(String sourcePath) {
        Activity activity = UnityPlayer.currentActivity;
        File sourceFile = new File(sourcePath);
        try {
            String fileName = sourceFile.getName();

            // Use MediaStore to create a shareable URI
            ContentValues values = new ContentValues();
            values.put(MediaStore.Downloads.DISPLAY_NAME, fileName);
            values.put(MediaStore.Downloads.MIME_TYPE, "application/zip");
            values.put(MediaStore.Downloads.IS_PENDING, 1);

            Uri collection = MediaStore.Downloads.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY);
            Uri destUri = activity.getContentResolver().insert(collection, values);

            if (destUri == null) {
                // Fallback: try cache dir with file provider approach
                ShareFileViaCache(sourceFile, activity);
                return;
            }

            // Copy file to MediaStore
            OutputStream outputStream = activity.getContentResolver().openOutputStream(destUri);
            if (outputStream == null) {
                activity.getContentResolver().delete(destUri, null, null);
                ShareFileViaCache(sourceFile, activity);
                return;
            }

            FileInputStream inputStream = new FileInputStream(sourceFile);
            byte[] buffer = new byte[8192];
            int length;
            while ((length = inputStream.read(buffer)) > 0) {
                outputStream.write(buffer, 0, length);
            }
            inputStream.close();
            outputStream.close();

            // Clear pending flag
            values.clear();
            values.put(MediaStore.Downloads.IS_PENDING, 0);
            activity.getContentResolver().update(destUri, values, null, null);

            // Share the file
            Intent shareIntent = new Intent(Intent.ACTION_SEND);
            shareIntent.setType("application/zip");
            shareIntent.putExtra(Intent.EXTRA_STREAM, destUri);
            shareIntent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            activity.startActivity(Intent.createChooser(shareIntent, "分享曲包"));
        } catch (Exception e) {
            e.printStackTrace();
            // Fallback: try sharing via cache file
            try {
                ShareFileViaCache(sourceFile, activity);
            } catch (Exception ex) {
                ex.printStackTrace();
            }
        }
    }

    private static void ShareFileViaCache(File sourceFile, Activity activity) throws Exception {
        File cacheDir = activity.getExternalFilesDir(null);
        if (cacheDir == null) {
            cacheDir = activity.getCacheDir();
        }
        File shareFile = new File(cacheDir, sourceFile.getName());

        // Copy to cache
        FileInputStream input = new FileInputStream(sourceFile);
        OutputStream output = new FileOutputStream(shareFile);
        byte[] buffer = new byte[8192];
        int length;
        while ((length = input.read(buffer)) > 0) {
            output.write(buffer, 0, length);
        }
        input.close();
        output.close();

        shareFile.setReadable(true, false);

        Uri shareUri = Uri.fromFile(shareFile);
        Intent shareIntent = new Intent(Intent.ACTION_SEND);
        shareIntent.setType("application/zip");
        shareIntent.putExtra(Intent.EXTRA_STREAM, shareUri);
        shareIntent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        activity.startActivity(Intent.createChooser(shareIntent, "分享曲包"));
    }

    /**
     * SubTask 8.5: 安卓端：保存视频到相册
     * 使用MediaStore API保存到指定相册目录
     *
     * @param sourcePath 源视频文件路径（Unity的临时文件路径）
     * @param filename   文件名（包含.mp4扩展名）
     * @param albumName  相册名称（如"OpenSekai_Rec"）
     */
    public static void saveVideoToGallery(String sourcePath, String filename, String albumName) {
        Activity activity = UnityPlayer.currentActivity;
        if (activity == null) {
            android.util.Log.e("ShareExportHelper", "Activity is null, cannot save video");
            return;
        }

        File sourceFile = new File(sourcePath);
        if (!sourceFile.exists()) {
            android.util.Log.e("ShareExportHelper", "Source file does not exist: " + sourcePath);
            return;
        }

        ContentResolver resolver = activity.getContentResolver();

        try {
            // SubTask 8.4: 使用MediaStore.Video.Media.EXTERNAL_CONTENT_URI
            Uri videoCollection;
            if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.Q) {
                // Android 10+ (API 29+): 使用RELATIVE_PATH
                videoCollection = MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY);
            } else {
                // Android 9及以下：使用EXTERNAL_CONTENT_URI
                videoCollection = MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
            }

            // 创建ContentValues设置视频元数据
            ContentValues videoValues = new ContentValues();

            // 设置文件名
            videoValues.put(MediaStore.Video.Media.DISPLAY_NAME, filename);

            // 设置MIME类型为视频MP4
            videoValues.put(MediaStore.Video.Media.MIME_TYPE, "video/mp4");

            // Android 10+ (API 29+): 设置相对路径到Movies或DCIM目录
            if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.Q) {
                // 优先使用Movies目录，更符合视频存储规范
                String relativePath = "Movies/" + albumName;
                videoValues.put(MediaStore.Video.Media.RELATIVE_PATH, relativePath);

                // 设置IS_PENDING标记，表示文件正在写入
                videoValues.put(MediaStore.Video.Media.IS_PENDING, 1);
            }

            // 使用ContentResolver.insert插入记录，获取视频URI
            Uri videoUri = resolver.insert(videoCollection, videoValues);

            if (videoUri == null) {
                android.util.Log.e("ShareExportHelper", "Failed to create video entry in MediaStore");
                return;
            }

            android.util.Log.d("ShareExportHelper", "Video URI created: " + videoUri.toString());

            // 使用ContentResolver.openOutputStream写入文件数据
            OutputStream outputStream = resolver.openOutputStream(videoUri);
            if (outputStream == null) {
                android.util.Log.e("ShareExportHelper", "Failed to open output stream for video URI");
                resolver.delete(videoUri, null, null);
                return;
            }

            // 从源文件读取数据并写入到MediaStore
            FileInputStream inputStream = new FileInputStream(sourceFile);
            byte[] buffer = new byte[8192];
            int bytesRead;
            long totalBytes = 0;

            while ((bytesRead = inputStream.read(buffer)) > 0) {
                outputStream.write(buffer, 0, bytesRead);
                totalBytes += bytesRead;
            }

            inputStream.close();
            outputStream.flush();
            outputStream.close();

            android.util.Log.d("ShareExportHelper", "Video saved successfully: " + totalBytes + " bytes");

            // Android 10+: 清除IS_PENDING标记，表示文件已完成
            if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.Q) {
                ContentValues updateValues = new ContentValues();
                updateValues.put(MediaStore.Video.Media.IS_PENDING, 0);
                resolver.update(videoUri, updateValues, null, null);
            }

            android.util.Log.i("ShareExportHelper", "Video saved to gallery: " + albumName + "/" + filename);

        } catch (Exception e) {
            android.util.Log.e("ShareExportHelper", "Error saving video to gallery: " + e.getMessage());
            e.printStackTrace();
        }
    }
}
