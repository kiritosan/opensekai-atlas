using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Server;
using OpenSekai.App.UI;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// 粘贴谱面链接 on the server list: the card opens on the clipboard's level link, reads typed and pasted
    /// text the way the clipboard prompt does, and 打开谱面 opens the level's page on top of the list.
    /// The links point at charts.test, which never answers.
    /// </summary>
    public sealed class ServerLevelLinkPasteTests
    {
        private string _root;
        private Func<string> _read;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "server-link-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _read = ClipboardImport.Read;
            ClipboardImport.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            ClipboardImport.Read = _read;
            ClipboardImport.ResetForTests();
            Directory.Delete(_root, true);
        }

        [UnityTest]
        public IEnumerator PastedLevelLinkOpensTheLevelPageOverTheList()
        {
            string clipboard = "看看这张谱 https://charts.test/levels/pasted-level 很好玩";
            ClipboardImport.Read = () => clipboard;
            var screen = ServerScreen.Create();
            screen.Registry = new ServerRegistry(_root);
            try
            {
                screen.SetPresented(true, false);
                var list = (ServerListPage)screen.Top;
                list.Root.GetComponentsInChildren<Button>(true).Single(button => button.name == "PasteLink").onClick.Invoke();
                yield return null;

                LevelLinkPastePanel panel = list.PasteLink;
                Assert.That(panel.IsOpen, Is.True);
                Assert.That(screen.HasOpenCard, Is.True, "the clipboard prompt waits while the card is open");
                TMP_InputField field = screen.ModalLayer.Cast<Transform>().Single(child => child.name == "PasteLevelLink")
                    .GetComponentsInChildren<TMP_InputField>(true).Single(input => input.name == "Link");
                Assert.That(field.text, Is.EqualTo("https://charts.test/levels/pasted-level"), "only the link, not the words around it");
                Assert.That(panel.Found, Is.EqualTo("charts.test  ·  pasted-level"));
                Assert.That(panel.CanOpen, Is.True);

                // A server's own address is no level.
                clipboard = "https://charts.test";
                panel.PasteClipboard();
                Assert.That(panel.CanOpen, Is.False);
                Assert.That(panel.Found, Is.Empty);
                Assert.That(panel.Note, Does.Contain("服务器地址"));

                clipboard = "  ";
                panel.PasteClipboard();
                Assert.That(panel.CanOpen, Is.False);
                Assert.That(panel.Note, Does.Contain("剪贴板是空的"));

                // Typed by hand, a sonolus:// link works too.
                field.text = "sonolus://charts.test/levels/typed";
                Assert.That(panel.CanOpen, Is.True);
                Assert.That(panel.Found, Is.EqualTo("charts.test  ·  typed"));

                panel.OpenLevel();
                Assert.That(panel.IsOpen, Is.False);
                Assert.That(screen.Top, Is.InstanceOf<SonolusLevelPage>());
                Assert.That(screen.HasExitPage, Is.False, "back from the level goes to the list under it");

                // The clipboard is empty and the card opens empty, with 打开谱面 off.
                yield return new WaitForSecondsRealtime(1f);
                screen.Pop();
                yield return new WaitForSecondsRealtime(1f);
                Assert.That(screen.Top, Is.SameAs(list));
                clipboard = string.Empty;
                list.OpenPasteLink();
                Assert.That(field.text, Is.Empty);
                Assert.That(panel.CanOpen, Is.False);
                Assert.That(list.TryHandleBack(), Is.True, "back closes the card");
                Assert.That(panel.IsOpen, Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }
    }
}
