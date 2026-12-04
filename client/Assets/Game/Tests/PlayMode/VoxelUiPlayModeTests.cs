using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MineOnline.Tests
{
    public sealed class VoxelUiPlayModeTests
    {
        private GameObject previousSoundObject;

        [SetUp]
        public void ConfigureVoxelContent()
        {
            previousSoundObject = GameObject.Find("UI Sound Effects");
            GameProductDefinition product = GameProductSettings.Load().Catalog.Products
                .Single(candidate => candidate.ProductId == "VoxalonOnline");
            GameContent.Configure(product.RuntimePackage.ContentCatalog, product.ProductContent);
        }

        [TearDown]
        public void ReleaseTestAudio()
        {
            GameContent.Configure(null, null);
            if (previousSoundObject == null)
            {
                GameObject soundObject = GameObject.Find("UI Sound Effects");
                if (soundObject != null) Object.DestroyImmediate(soundObject);
            }
        }


        [Test]
        public void ConnectionStatusView_ShowsMainMenuAndDisablesRetryDuringAttempts()
        {
            GameObject hostObject = new GameObject("ReconnectViewHost");
            GameObject networkObject = new GameObject("ReconnectViewNetwork");
            try
            {
                AppScreenHost host = hostObject.AddComponent<AppScreenHost>();
                host.Initialize(hostObject.transform);
                NetworkManager network = networkObject.AddComponent<NetworkManager>();
                ConnectionStatusView view = networkObject.AddComponent<ConnectionStatusView>();
                int menuCalls = 0;
                view.Initialize(network, host, () => menuCalls++);
                host.ShowExclusive(view.ScreenId);
                Transform panel = view.Root.transform.Find("ConnectionPanel");
                var retry = panel.Find("RetryConnection").GetComponent<UnityEngine.UI.Button>();
                var mainMenu = panel.Find("ReturnToMainMenu").GetComponent<UnityEngine.UI.Button>();

                view.Apply(new AppFlowSnapshot(AppFlowState.Connecting, ConnectionStatusKind.Connecting,
                    "Подключаемся к серверу…", false));
                Assert.That(mainMenu.gameObject.activeSelf, Is.True);
                Assert.That(retry.interactable, Is.False);

                view.Apply(new AppFlowSnapshot(AppFlowState.Connecting, ConnectionStatusKind.Reconnecting,
                    "Переподключаемся к серверу…", false));
                Assert.That(mainMenu.gameObject.activeSelf, Is.True);
                Assert.That(retry.gameObject.activeSelf, Is.True);
                Assert.That(retry.interactable, Is.False);

                view.Apply(new AppFlowSnapshot(AppFlowState.Synchronizing, ConnectionStatusKind.Synchronizing,
                    "Синхронизируем мир и инвентарь…", false));
                Assert.That(mainMenu.gameObject.activeSelf, Is.True);
                Assert.That(retry.interactable, Is.False);

                view.Apply(new AppFlowSnapshot(AppFlowState.Error, ConnectionStatusKind.Failed,
                    "Не удалось подключиться к серверу", true));
                Assert.That(mainMenu.gameObject.activeSelf, Is.True);
                Assert.That(retry.interactable, Is.True);
                mainMenu.onClick.Invoke();
                Assert.That(menuCalls, Is.EqualTo(1));

                view.Apply(new AppFlowSnapshot(AppFlowState.Error, ConnectionStatusKind.Incompatible,
                    "Версия игры не совпадает с версией сервера", true));
                Assert.That(mainMenu.gameObject.activeSelf, Is.True);
                Assert.That(retry.interactable, Is.True);

                view.Apply(new AppFlowSnapshot(AppFlowState.Connecting, ConnectionStatusKind.Reconnecting,
                    "Переподключаемся к серверу…", false));
                Assert.That(retry.interactable, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(networkObject);
                UnityEngine.Object.DestroyImmediate(hostObject);
            }
        }

        [Test]
        public void MinecraftButtonFactory_CreatesCenteredDefaultTextAndInvokesClick()
        {
            var root = new GameObject("Buttons", typeof(RectTransform));
            int clicks = 0;
            IClientGameUiLayer layer = null;
            try
            {
                ClientGameUiService ui = root.AddComponent<ClientGameUiService>();
                ui.Initialize(root.transform);
                layer = ui.CreateLayerHandle("TestButtons");
                RectTransform parent = ((IUguiClientGameUiContainer)layer.Root).RectTransform;
                UnityEngine.UI.Button button = MinecraftButtonFactory.Create(parent, "TestButton",
                    () => clicks++);

                Assert.That(button.transform.Find("Text"), Is.Not.Null);
                Assert.That(button.transform.Find("Icon"), Is.Null);
                Assert.That(button.image.sprite, Is.Not.Null);
                Assert.That(button.spriteState.pressedSprite, Is.Not.Null);
                button.onClick.Invoke();
                Assert.That(clicks, Is.EqualTo(1));
            }
            finally
            {
                layer?.Dispose();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
