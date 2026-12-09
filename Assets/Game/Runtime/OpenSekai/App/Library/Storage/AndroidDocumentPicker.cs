using System;
using System.IO;
using System.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using UnityEngine;
using UnityEngine.Scripting;

namespace OpenSekai.App.Library
{
    /// <summary>
    /// Receives one Android document result. Callers own the cache copy returned by an open request.
    /// The plugin sends each step as a message and also keeps it: the game asks for it every second, so a
    /// message lost on the way ("received" or the answer) never leaves a pick waiting for good (X-G1).
    /// </summary>
    internal sealed class AndroidDocumentPicker : MonoBehaviour
    {
        /// <summary>
        /// How long after the game is in front again a result may still come before the pick counts as
        /// cancelled. The system delivers it before the game resumes; a copy that follows says "received"
        /// first, so a long one is not taken for a cancelled pick.
        /// </summary>
        internal const float RESULT_GRACE_SECONDS = 5f;

        /// <summary>How often the game asks the plugin where the pick stands.</summary>
        internal const float OUTCOME_POLL_SECONDS = 1f;

        /// <summary>
        /// How long a copy may run once the picker gave its document. Generous, since a large package from a
        /// cloud provider is slow, but a provider that stalls does not keep every later pick busy for good.
        /// </summary>
        internal const float COPY_DEADLINE_SECONDS = 600f;

        private const string PLUGIN = "com.opensekai.ShareExportHelper";

        private static AndroidDocumentPicker _active;
        private readonly TaskCompletionSource<string> _result = new TaskCompletionSource<string>();
        private bool _received;
        private float _receivedAt;
        private float _focusedAt = -1f;
        private float _nextOutcomePoll;

        /// <summary>The plugin and the clock, replaced by tests: Android's bridge is not there in the editor.</summary>
        internal Func<string> PollPlugin;
        internal Action AbandonPlugin;
        internal Func<float> Clock = () => Time.realtimeSinceStartup;

        internal Task<string> Result => _result.Task;

        internal static Task<string> OpenSongPackageAsync() =>
            PickAsync("OpenSongPackage", receiver => new object[] { receiver, nameof(OnDocument) });
        internal static Task<string> OpenResourcePackAsync() =>
            PickAsync("OpenResourcePack", receiver => new object[] { receiver, nameof(OnDocument), MaterialPackArchive.MAX_ZIP_BYTES });

        /// <summary>Whether a pick is still waiting for its answer.</summary>
        internal static bool IsBusy => _active != null;

        internal static Task<string> OpenPlayerBackupAsync() => PickAsync("OpenPlayerBackup", PlayerBackupArguments);
        internal static Task<string> SaveAsync(string source) =>
            PickAsync("SaveAndShare", receiver => new object[] { source, receiver, nameof(OnDocument) });

        internal static object[] PlayerBackupArguments(string receiver) =>
            new object[] { receiver, nameof(OnDocument), ProfileBackupArchive.MAX_ARCHIVE_BYTES };

        private static async Task<string> PickAsync(string method, Func<string, object[]> arguments)
        {
            if (_active != null) throw new InvalidOperationException("已有文件选择操作正在进行。");
            var receiver = new GameObject("OpenSekaiDocumentPicker-" + Guid.NewGuid().ToString("N"));
            DontDestroyOnLoad(receiver);
            _active = receiver.AddComponent<AndroidDocumentPicker>();
            try
            {
                using var java = new AndroidJavaClass(PLUGIN);
                java.CallStatic(method, arguments(receiver.name));
                return await _active._result.Task;
            }
            finally
            {
                _active = null;
                // The answer was delivered: the plugin's copy of it goes, the file stays with the caller.
                Call(java => java.CallStatic("Forget", receiver.name));
                Destroy(receiver);
            }
        }

        private static void Call(Action<AndroidJavaClass> call)
        {
            try
            {
                using var java = new AndroidJavaClass(PLUGIN);
                call(java);
            }
            catch (Exception exception) when (exception is AndroidJavaException || exception is InvalidOperationException)
            {
                Debug.LogWarning("[Documents] " + exception.Message);
            }
        }

        /// <summary>Where the pick stands: its answer, "received" while the copy runs, or null while nothing came.</summary>
        private string Poll()
        {
            if (PollPlugin != null) return PollPlugin();
            string state = null;
            Call(java => state = java.CallStatic<string>("Poll", gameObject.name));
            return state;
        }

        [Preserve]
        public void OnDocument(string message)
        {
            if (!_received)
            {
                _received = true;
                _receivedAt = Clock();
            }

            if (message == "received") return;
            if (message == "cancelled") _result.TrySetResult(null);
            else if (message == "success") _result.TrySetResult(string.Empty);
            else if (message.StartsWith("success:", StringComparison.Ordinal) && message.Length > 8)
                _result.TrySetResult(message.Substring(8));
            else _result.TrySetException(new IOException(message.StartsWith("error:", StringComparison.Ordinal)
                ? message.Substring(6) : message));
        }

        // The picker covers the game: focus goes and comes back when it closes.
        private void OnApplicationFocus(bool focused) => SetFocus(focused);

        internal void SetFocus(bool focused) => _focusedAt = focused ? Clock() : -1f;

        private void Update() => Tick();

        internal void Tick()
        {
            if (_result.Task.IsCompleted) return;
            float now = Clock();
            if (now >= _nextOutcomePoll)
            {
                _nextOutcomePoll = now + OUTCOME_POLL_SECONDS;
                string state = Poll();
                if (state != null) OnDocument(state);
                if (_result.Task.IsCompleted) return;
            }

            if (_received)
            {
                if (now - _receivedAt < COPY_DEADLINE_SECONDS) return;
                GiveUp("[Documents] The copy ran past its deadline; the pick failed.", new IOException("复制文件超时，请重试。"));
                return;
            }

            if (_focusedAt < 0f || now - _focusedAt < RESULT_GRACE_SECONDS) return;
            // Asked once more right before giving up: a "received" that was lost is not taken for a cancel.
            string late = Poll();
            if (late != null)
            {
                OnDocument(late);
                return;
            }

            // Back in the game and no answer came: rather than waiting for good and refusing every later
            // pick as busy, it is a cancelled one, and the plugin forgets it too.
            GiveUp("[Documents] The file picker closed without an answer; treated as cancelled.", null);
        }

        /// <summary>Stops waiting: the plugin drops the pick, deleting whatever its copy makes after this.</summary>
        private void GiveUp(string warning, Exception error)
        {
            Debug.LogWarning(warning);
            if (AbandonPlugin != null) AbandonPlugin();
            else Call(java => java.CallStatic("Abandon", gameObject.name));
            if (error != null) _result.TrySetException(error);
            else _result.TrySetResult(null);
        }
    }
}
