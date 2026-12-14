using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Localization;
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

        /// <summary>
        /// How long the system may take to put the picker over the game. Cold starts take a few seconds; past
        /// this it is not coming, and the page says so rather than waiting for good.
        /// </summary>
        internal const float LAUNCH_DEADLINE_SECONDS = 15f;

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
        private float _launchedAt = -1f;
        private bool _left;
        private float _focusedAt = -1f;
        private float _nextOutcomePoll;

        /// <summary>The plugin and the clock, replaced by tests: Android's bridge is not there in the editor.</summary>
        internal Func<string> PollPlugin;
        internal Action AbandonPlugin;
        internal Func<float> Clock = () => Time.realtimeSinceStartup;

        /// <summary>Told on the main thread when the pick moves on.</summary>
        internal Action<DocumentPickStage> OnStage;

        internal Task<string> Result => _result.Task;

        // Cancelling gives the pick up wherever it stands: a picker still to come is ignored, a copy stops
        // and deletes its file.
        internal static Task<string> OpenSongPackageAsync(Action<DocumentPickStage> onStage = null, CancellationToken cancel = default) =>
            PickAsync("OpenSongPackage", receiver => new object[] { receiver, nameof(OnDocument) }, onStage, cancel);
        internal static Task<string> OpenBackgroundAsync(long limit, CancellationToken cancel) =>
            PickAsync("OpenBackground", receiver => new object[] { receiver, nameof(OnDocument), limit }, null, cancel);

        internal static Task<string> OpenResourcePackAsync(Action<DocumentPickStage> onStage = null, CancellationToken cancel = default) =>
            PickAsync("OpenResourcePack", receiver => new object[] { receiver, nameof(OnDocument), MaterialPackStore.MAX_COLLECTION_BYTES },
                onStage, cancel);

        /// <summary>Whether a pick is still waiting for its answer.</summary>
        internal static bool IsBusy => _active != null;

        internal static Task<string> OpenPlayerBackupAsync(Action<DocumentPickStage> onStage = null, CancellationToken cancel = default) =>
            PickAsync("OpenPlayerBackup", PlayerBackupArguments, onStage, cancel);
        internal static Task<string> OpenCustomizationAsync(long limit, CancellationToken cancel) =>
            PickAsync("OpenPlayerBackup", receiver => new object[] { receiver, nameof(OnDocument), limit }, null, cancel);
        internal static Task<string> SaveAsync(string source) =>
            PickAsync("SaveAndShare", receiver => new object[] { source, receiver, nameof(OnDocument) });

        internal static object[] PlayerBackupArguments(string receiver) =>
            new object[] { receiver, nameof(OnDocument), ProfileBackupArchive.MAX_ARCHIVE_BYTES };

        private static async Task<string> PickAsync(string method, Func<string, object[]> arguments,
            Action<DocumentPickStage> onStage = null, CancellationToken cancel = default)
        {
            cancel.ThrowIfCancellationRequested();
            if (_active != null) throw new InvalidOperationException(L.T("已有文件选择操作正在进行。"));
            var receiver = new GameObject("OpenSekaiDocumentPicker-" + Guid.NewGuid().ToString("N"));
            DontDestroyOnLoad(receiver);
            AndroidDocumentPicker picker = _active = receiver.AddComponent<AndroidDocumentPicker>();
            picker.OnStage = onStage;
            try
            {
                using var java = new AndroidJavaClass(PLUGIN);
                java.CallStatic(method, arguments(receiver.name));
                picker.MarkLaunched();
                using CancellationTokenRegistration registration = cancel.Register(picker.Cancel);
                return await picker._result.Task;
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
                if (message == "received") OnStage?.Invoke(DocumentPickStage.Reading);
            }

            if (message == "received") return;
            if (message == "cancelled") _result.TrySetResult(null);
            else if (message == "success") _result.TrySetResult(string.Empty);
            else if (message.StartsWith("success:", StringComparison.Ordinal) && message.Length > 8)
                _result.TrySetResult(message.Substring(8));
            else if (message == "unavailable")
                _result.TrySetException(new DocumentPickerUnavailableException(L.T("没有可用的系统文件选择器，请在系统设置中启用「文件」应用。")));
            else _result.TrySetException(new IOException(message.StartsWith("error:", StringComparison.Ordinal)
                ? message.Substring(6) : message));
        }

        // The picker covers the game: focus goes and comes back when it closes.
        private void OnApplicationFocus(bool focused) => SetFocus(focused);

        private void OnApplicationPause(bool paused)
        {
            if (paused) Leave();
            else if (_focusedAt < 0f) SetFocus(true);
        }

        internal void SetFocus(bool focused)
        {
            if (!focused)
            {
                _focusedAt = -1f;
                Leave();
            }
            else if (_left)
            {
                // Unity also reports the focus the game already has to a new object: that is no return.
                _focusedAt = Clock();
            }
        }

        /// <summary>Something came over the game: the picker is up.</summary>
        private void Leave()
        {
            if (_left || _launchedAt < 0f) return;
            _left = true;
            if (!_received) OnStage?.Invoke(DocumentPickStage.Choosing);
        }

        /// <summary>The system was asked for the picker; from here it has <see cref="LAUNCH_DEADLINE_SECONDS"/> to show it.</summary>
        internal void MarkLaunched() => _launchedAt = Clock();

        /// <summary>The player stopped waiting.</summary>
        internal void Cancel()
        {
            if (!_result.Task.IsCompleted) GiveUp("[Documents] The pick was cancelled in the game.", new OperationCanceledException());
        }

        private void Update() => Tick();

        internal void Tick()
        {
            if (_result.Task.IsCompleted || _launchedAt < 0f) return;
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
                GiveUp("[Documents] The copy ran past its deadline; the pick failed.", new IOException(L.T("复制文件超时，请重试。")));
                return;
            }

            if (!_left)
            {
                // The game never lost the screen: the system was asked for the picker and did not bring it.
                if (now - _launchedAt < LAUNCH_DEADLINE_SECONDS) return;
                GiveUp("[Documents] The file picker never opened.", new DocumentPickerUnavailableException(L.T("系统文件选择器没有打开，请重试。")));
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
