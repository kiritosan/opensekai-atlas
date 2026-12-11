using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Server;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Sonolus;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// 编辑 on a server's ⋯ card opens the 添加服务器 card on that server and saves into it.
    /// The addresses used need no network: an unchanged one and opensekai.com.
    /// </summary>
    public sealed class ServerEditPanelTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "server-edit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        private static Button ButtonIn(Transform root, string name) =>
            root.GetComponentsInChildren<Button>(true).Single(button => button.name == name);

        private static TMP_InputField FieldIn(Transform root, string name) =>
            root.GetComponentsInChildren<TMP_InputField>(true).Single(field => field.name == name);

        [UnityTest]
        public IEnumerator EditOpensTheAddCardOnTheServerAndSavesIntoIt()
        {
            var screen = ServerScreen.Create();
            var registry = new ServerRegistry(_root);
            screen.Registry = registry;
            ServerEntry entry = registry.TryAdd(ServerKind.Sonolus, "Coconut", "https://coconut.sonolus.com/next-sekai", out string error);
            Assert.That(entry, Is.Not.Null, error);
            var add = new ServerAddPanel(screen, null);
            var actions = new ServerActionsPanel(screen, add.OpenEdit);
            try
            {
                screen.SetPresented(true, false);
                // The screen's own server list has these cards too; this test's are the last made.
                Transform addRoot = screen.ModalLayer.Cast<Transform>().Last(child => child.name == "AddServer");
                Transform actionsRoot = screen.ModalLayer.Cast<Transform>().Last(child => child.name == "ServerActions");

                actions.Open(entry);
                yield return null;
                Assert.That(actions.IsOpen, Is.True);
                Assert.That(ButtonIn(actionsRoot, "Edit").gameObject.activeSelf, Is.True);
                ButtonIn(actionsRoot, "Edit").onClick.Invoke();
                yield return null;

                Assert.That(add.IsOpen, Is.True);
                Assert.That(add.Editing, Is.SameAs(entry));
                var texts = addRoot.GetComponentsInChildren<TMP_Text>(true).Select(text => text.text).ToList();
                Assert.That(texts, Is.SupersetOf(new[] { "编辑服务器", "保存" }));
                Assert.That(FieldIn(addRoot, "Address").text, Is.EqualTo(entry.Address));
                Assert.That(FieldIn(addRoot, "Name").text, Is.EqualTo("Coconut"));

                // The same address: only the name changes, without asking the server.
                FieldIn(addRoot, "Name").text = "椰子";
                ButtonIn(addRoot, "Confirm").onClick.Invoke();
                Assert.That(add.IsOpen, Is.False);
                Assert.That(entry.Name, Is.EqualTo("椰子"));
                Assert.That(entry.Kind, Is.EqualTo(ServerKind.Sonolus));

                // A new address is sorted again: opensekai.com is a website.
                actions.Open(entry);
                ButtonIn(actionsRoot, "Edit").onClick.Invoke();
                FieldIn(addRoot, "Address").text = "opensekai.com/next/";
                ButtonIn(addRoot, "Confirm").onClick.Invoke();
                Assert.That(add.IsOpen, Is.False);
                Assert.That(entry.Kind, Is.EqualTo(ServerKind.WebView));
                Assert.That(entry.Address, Is.EqualTo("https://opensekai.com/next/"));
                Assert.That(new ServerRegistry(_root).Servers.Single().Name, Is.EqualTo("椰子"));

                add.Open();
                yield return null;
                Assert.That(add.Editing, Is.Null);
                Assert.That(addRoot.GetComponentsInChildren<TMP_Text>(true).Select(text => text.text), Does.Contain("添加服务器"));
                Assert.That(FieldIn(addRoot, "Address").text, Is.Empty);
            }
            finally
            {
                add.Dispose();
                actions.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // review-1 (2026-12-09) P1-4: saved server settings can be cleared from the edit card without asking the server,
        // the way out when the settings card itself cannot be read.
        [UnityTest]
        public IEnumerator SavedServerSettingsAreClearedFromTheEditCardWithoutARequest()
        {
            var screen = ServerScreen.Create();
            var registry = new ServerRegistry(_root);
            screen.Registry = registry;
            ServerEntry entry = registry.TryAdd(ServerKind.Sonolus, "Coconut", "https://coconut.sonolus.com/next-sekai", out string error);
            Assert.That(registry.TrySaveConfiguration(entry, new[]
            {
                new KeyValuePair<string, string>("type", SonolusSearch.CONFIGURATION_TYPE),
                new KeyValuePair<string, string>("levelbg", "black")
            }, out error), Is.True, error);
            var add = new ServerAddPanel(screen, null);
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                asked.Add(url);
                return null;
            };
            try
            {
                screen.SetPresented(true, false);
                Transform addRoot = screen.ModalLayer.Cast<Transform>().Last(child => child.name == "AddServer");
                add.OpenEdit(entry);
                yield return null;
                Assert.That(add.CanClearSettings, Is.True);

                ButtonIn(addRoot, "ClearSettings").onClick.Invoke();
                Assert.That(entry.Configuration, Is.Null);
                Assert.That(new ServerRegistry(_root).Servers.Single().Configuration, Is.Null);
                Assert.That(add.CanClearSettings, Is.False);
                Assert.That(asked, Is.Empty);

                add.Close();
                add.OpenEdit(entry);
                Assert.That(add.CanClearSettings, Is.False, "nothing saved, nothing to clear");
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                add.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        // review-check 七: an /info whose buttons array is empty is a Sonolus server with no charts. The card says so
        // and adds nothing, instead of taking the address as a website.
        [UnityTest]
        public IEnumerator AServerThatOffersNoChartsIsNotAdded()
        {
            string info = Path.Combine(_root, "info.json");
            File.WriteAllText(info, "{\"title\":\"Empty\",\"buttons\":[]}");
            var asked = new List<string>();
            Func<string, string> previous = SonolusClient.CaptureResponder;
            SonolusClient.CaptureResponder = url =>
            {
                asked.Add(new Uri(url).AbsolutePath);
                return new Uri(info).AbsoluteUri;
            };
            var screen = ServerScreen.Create();
            var registry = new ServerRegistry(_root);
            screen.Registry = registry;
            var add = new ServerAddPanel(screen, null);
            try
            {
                screen.SetPresented(true, false);
                Transform addRoot = screen.ModalLayer.Cast<Transform>().Last(child => child.name == "AddServer");
                add.Open();
                yield return null;
                FieldIn(addRoot, "Address").text = "charts.test";
                ButtonIn(addRoot, "Confirm").onClick.Invoke();
                TMP_Text error = addRoot.GetComponentsInChildren<TMP_Text>(true).Single(text => text.name == "Error");
                for (int i = 0; i < 120 && string.IsNullOrEmpty(error.text); i++) yield return null;

                Assert.That(error.text, Is.EqualTo("这是 Sonolus 服务器，但没有提供谱面。"));
                Assert.That(add.IsOpen, Is.True);
                Assert.That(registry.Servers, Is.Empty);
                Assert.That(asked, Is.EqualTo(new[] { "/sonolus/info" }));
                Assert.That(ButtonIn(addRoot, "Confirm").interactable, Is.True, "ready to try another address");
            }
            finally
            {
                SonolusClient.CaptureResponder = previous;
                add.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator AListChangedWhileItsCardsAreBuiltStartsOverInsteadOfAddingASecondSet()
        {
            var screen = ServerScreen.Create();
            var registry = new ServerRegistry(_root);
            screen.Registry = registry;
            for (int i = 0; i < 4; i++)
            {
                Assert.That(registry.TryAdd(ServerKind.Sonolus, "S" + i, "https://s" + i + ".example", out string error), Is.Not.Null, error);
            }

            var list = new ServerListPage(screen);
            try
            {
                screen.SetPresented(true, false);
                IEnumerator<object> build = list.Build().GetEnumerator();
                // Past the page's own steps and into its cards, with the cascade running over them.
                for (int i = 0; i < 6; i++) Assert.That(build.MoveNext(), Is.True);
                list.PlayEnter();

                Assert.That(registry.TryAdd(ServerKind.Sonolus, "S4", "https://s4.example", out string added), Is.Not.Null, added);
                while (build.MoveNext()) { }
                for (int i = 0; i < 10; i++) yield return null;

                string[] cards = list.Root.GetComponentsInChildren<RectTransform>(true)
                    .Where(rect => rect.name.StartsWith("Server-", StringComparison.Ordinal))
                    .Select(rect => rect.name).ToArray();
                Assert.That(cards, Is.EquivalentTo(registry.Servers.Select(server => "Server-" + server.Id)), "one card a server, no leftovers");
            }
            finally
            {
                list.Dispose();
                UnityEngine.Object.Destroy(screen.gameObject);
            }
        }
    }
}
