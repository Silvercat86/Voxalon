using System.Reflection;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace MineOnline.Tests
{
    public sealed class ServerUiCompatibilityTests
    {
        [Test]
        public void CatalogWindowWithoutOptionalChromeFieldsIsAccepted()
        {
            const string json = "{\"id\":\"shop.buy\",\"template\":\"catalog_details\"," +
                "\"title\":\"Магазин\",\"size\":\"normal\",\"summary\":\"Монеты: 100\",\"items\":[]," +
                "\"titleStyle\":{},\"closeStyle\":{}}";
            JsonServerUiWindow source = JsonUtility.FromJson<JsonServerUiWindow>(json);
            MethodInfo convert = typeof(OnlineGameSession).GetMethod("ConvertServerUiWindow",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.That(convert, Is.Not.Null);
            ServerUiWindow window = (ServerUiWindow)convert.Invoke(null, new object[] { source, 1u });

            Assert.That(window, Is.Not.Null);
            Assert.That(window.Id, Is.EqualTo("shop.buy"));
            Assert.That(window.WindowAnchor, Is.Null);
            Assert.That(window.TitleStyle, Is.Null);
            Assert.That(window.CloseStyle, Is.Null);
        }

        [Test]
        public void PanelPrimitiveWithEmptyOptionalOptionLabelsIsAccepted()
        {
            const string json = "{\"id\":\"list.panel\",\"kind\":\"panel\",\"x\":35," +
                "\"y\":100,\"width\":1170,\"height\":565,\"text\":\"\"," +
                "\"color\":\"#202934EE\",\"fontSize\":0,\"optionsI18n\":{}}";
            JsonServerUiPrimitive source = JsonUtility.FromJson<JsonServerUiPrimitive>(json);
            MethodInfo convert = typeof(OnlineGameSession).GetMethod("ConvertServerUiPrimitive",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.That(convert, Is.Not.Null);
            ServerUiPrimitive primitive = (ServerUiPrimitive)convert.Invoke(null, new object[] { source });

            Assert.That(primitive, Is.Not.Null);
            Assert.That(primitive.Id, Is.EqualTo("list.panel"));
        }

        [Test]
        public void LargeServerCanvasAcceptsChestSizedSlotsAndChrome()
        {
            const string json = "{\"id\":\"server.chest\",\"template\":\"primitive_canvas\"," +
                "\"title\":\"Chest\",\"size\":\"normal\",\"summary\":\"\",\"items\":[]," +
                "\"width\":1820,\"height\":720," +
                "\"titleStyle\":{\"x\":32,\"y\":22,\"width\":1756,\"height\":50," +
                "\"fontSize\":36,\"hidden\":true}," +
                "\"primitives\":[{\"id\":\"chest.17\",\"kind\":\"item_slot\"," +
                "\"x\":1644,\"y\":388,\"width\":140,\"height\":140," +
                "\"text\":\"\",\"fontSize\":32,\"containerKind\":\"chest\"," +
                "\"containerId\":1,\"slot\":17}]}";
            JsonServerUiWindow source = JsonUtility.FromJson<JsonServerUiWindow>(json);
            MethodInfo convert = typeof(OnlineGameSession).GetMethod("ConvertServerUiWindow",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.That(convert, Is.Not.Null);
            ServerUiWindow window = (ServerUiWindow)convert.Invoke(null, new object[] { source, 1u });

            Assert.That(window, Is.Not.Null);
            Assert.That(window.CanvasWidth, Is.EqualTo(1820f));
            Assert.That(window.TitleStyle.Width, Is.EqualTo(1756f));
            Assert.That(window.Primitives[0].Width, Is.EqualTo(140f));
        }

        [Test]
        public void FilledImagePrimitiveAcceptsAnimationParameters()
        {
            const string json = "{\"id\":\"furnace.arrow\",\"kind\":\"filled_image\"," +
                "\"x\":1160,\"y\":120,\"width\":142,\"height\":100," +
                "\"text\":\"\",\"fontSize\":0,\"asset\":\"furnace_arrow\"," +
                "\"value\":2000,\"min\":0,\"max\":10000,\"fillRate\":1000," +
                "\"fillDirection\":\"left_to_right\"}";
            JsonServerUiPrimitive source = JsonUtility.FromJson<JsonServerUiPrimitive>(json);
            MethodInfo convert = typeof(OnlineGameSession).GetMethod("ConvertServerUiPrimitive",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.That(convert, Is.Not.Null);
            ServerUiPrimitive primitive = (ServerUiPrimitive)convert.Invoke(null, new object[] { source });

            Assert.That(primitive, Is.Not.Null);
            Assert.That(primitive.Kind, Is.EqualTo("filled_image"));
            Assert.That(primitive.FillRate, Is.EqualTo(1000f));
            Assert.That(primitive.FillDirection, Is.EqualTo("left_to_right"));
            var root = new GameObject("FilledImageTest", typeof(RectTransform),
                typeof(UnityEngine.UI.Image));
            var fillObject = new GameObject("Fill", typeof(RectTransform),
                typeof(UnityEngine.UI.Image));
            fillObject.transform.SetParent(root.transform, false);
            try
            {
                var fill = fillObject.GetComponent<UnityEngine.UI.Image>();
                root.AddComponent<ServerPrimitiveFilledImage>().Configure(primitive, fill);
                Assert.That(fill.type, Is.EqualTo(UnityEngine.UI.Image.Type.Filled));
                Assert.That(fill.fillMethod, Is.EqualTo(UnityEngine.UI.Image.FillMethod.Horizontal));
                Assert.That(fill.fillOrigin, Is.EqualTo(0));
                Assert.That(fill.fillAmount, Is.EqualTo(.2f).Within(.001f));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void UiPatchKeepsUnchangedPrimitivesAndParsesChangedOnes()
        {
            const string json = "{\"baseRevision\":4,\"uiRevision\":5,\"coins\":7," +
                "\"windowPatches\":[{\"id\":\"server.test\",\"primitives\":[{" +
                "\"id\":\"label\",\"kind\":\"text\",\"x\":0,\"y\":0," +
                "\"width\":100,\"height\":30,\"text\":\"New\",\"fontSize\":20}]," +
                "\"modalPrimitives\":[]}]}";
            JsonWelcomePayload patch = JsonUtility.FromJson<JsonWelcomePayload>(json);
            MethodInfo convert = typeof(OnlineGameSession).GetMethod("ConvertServerUiPrimitive",
                BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo merge = typeof(OnlineGameSession).GetMethod("MergePrimitiveChanges",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(convert, Is.Not.Null);
            Assert.That(merge, Is.Not.Null);
            var oldLabel = (ServerUiPrimitive)convert.Invoke(null, new object[] {
                JsonUtility.FromJson<JsonServerUiPrimitive>(
                    "{\"id\":\"label\",\"kind\":\"text\",\"x\":0,\"y\":0," +
                    "\"width\":100,\"height\":30,\"text\":\"Old\",\"fontSize\":20}") });
            var oldOther = (ServerUiPrimitive)convert.Invoke(null, new object[] {
                JsonUtility.FromJson<JsonServerUiPrimitive>(
                    "{\"id\":\"other\",\"kind\":\"text\",\"x\":0,\"y\":40," +
                    "\"width\":100,\"height\":30,\"text\":\"Keep\",\"fontSize\":20}") });
            var merged = (ServerUiPrimitive[])merge.Invoke(null, new object[] {
                new ServerUiPrimitive[] { oldLabel, oldOther }, patch.windowPatches[0].primitives, 1240f, 720f });
            Assert.That(patch.baseRevision, Is.EqualTo(4u));
            Assert.That(merged[0].Text, Is.EqualTo("New"));
            Assert.That(merged[1], Is.SameAs(oldOther));
        }

        [Test]
        public void AddingListRowKeepsExistingElement()
        {
            const string oldJson = "{\"id\":\"server.list\",\"template\":\"primitive_canvas\"," +
                "\"title\":\"List\",\"size\":\"normal\",\"summary\":\"\",\"items\":[]," +
                "\"primitives\":[{\"id\":\"row.a\",\"kind\":\"text\",\"x\":10," +
                "\"y\":100,\"width\":200,\"height\":30,\"text\":\"A\",\"fontSize\":20}]}";
            const string newJson = "{\"id\":\"server.list\",\"template\":\"primitive_canvas\"," +
                "\"title\":\"List\",\"size\":\"normal\",\"summary\":\"\",\"items\":[]," +
                "\"primitives\":[{\"id\":\"row.a\",\"kind\":\"text\",\"x\":10," +
                "\"y\":100,\"width\":200,\"height\":30,\"text\":\"A\",\"fontSize\":20}," +
                "{\"id\":\"row.b\",\"kind\":\"text\",\"x\":10,\"y\":140," +
                "\"width\":200,\"height\":30,\"text\":\"B\",\"fontSize\":20}]}";
            MethodInfo convert = typeof(OnlineGameSession).GetMethod("ConvertServerUiWindow",
                BindingFlags.NonPublic | BindingFlags.Static);
            ServerUiWindow oldWindow = (ServerUiWindow)convert.Invoke(null,
                new object[] { JsonUtility.FromJson<JsonServerUiWindow>(oldJson), 1u });
            ServerUiWindow newWindow = (ServerUiWindow)convert.Invoke(null,
                new object[] { JsonUtility.FromJson<JsonServerUiWindow>(newJson), 2u });
            var owner = new GameObject("UiReconcileTest");
            var ui = owner.AddComponent<ClientGameUiService>();
            ui.Initialize(owner.transform);
            using IClientGameUiLayer layer = ui.CreateLayerHandle("ReconcileTest");
            var frame = new GameObject("Frame", typeof(RectTransform),
                typeof(UnityEngine.UI.Image));
            frame.transform.SetParent(((IUguiClientGameUiContainer)layer.Root).RectTransform, false);
            var title = new GameObject("Title", typeof(RectTransform));
            title.transform.SetParent(frame.transform, false);
            var oldRow = new GameObject("row.a", typeof(RectTransform));
            oldRow.transform.SetParent(frame.transform, false);
            try
            {
                var view = owner.AddComponent<ServerPrimitiveView>();
                typeof(ServerPrimitiveView).GetField("root", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(view, frame.transform);
                typeof(ServerPrimitiveView).GetField("window", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(view, oldWindow);
                var rendered = (Dictionary<string, Transform>)typeof(ServerPrimitiveView)
                    .GetField("rendered", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(view);
                rendered.Add("row.a", oldRow.transform);
                view.Apply(newWindow);
                Assert.That(frame.transform.Find("row.a"), Is.SameAs(oldRow.transform));
                Assert.That(frame.transform.Find("row.b"), Is.Not.Null);
            }
            finally { Object.DestroyImmediate(owner); }
        }
    }
}
