using System.Collections;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace MineOnline.Tests
{
    public sealed class GameModeMenuTests
    {
        [UnityTest]
        public IEnumerator LocalProductMenu_UsesModeTitleAndStartsLocalAction()
        {
            var owner = new GameObject("Mode menu test");
            try
            {
                AppScreenHost host = owner.AddComponent<AppScreenHost>();
                host.Initialize(owner.transform);
                StartupMainMenuView menu = owner.AddComponent<StartupMainMenuView>();
                int localStarts = 0;
                menu.Initialize(host, () => localStarts++, () => Assert.Fail("Online opened"),
                    () => { }, () => { }, true, true, "Dig Through");
                host.ShowExclusive(menu.ScreenId);
                Assert.That(menu.Root.transform.Find("Account"), Is.Null);
                Assert.That(menu.Root.transform.Find("Online"), Is.Null);
                Assert.That(menu.Root.transform.Find("Title").GetComponent<TMP_Text>().text, Is.EqualTo("Dig Through"));
                Assert.That(menu.Root.transform.Find("ServerMessage").GetComponent<TMP_Text>().text, Is.Empty);
                Button play = menu.Root.transform.Find("Play").GetComponent<Button>();
                Assert.That(play.interactable, Is.True);
                play.onClick.Invoke();
                Assert.That(localStarts, Is.EqualTo(1));
            }
            finally { Object.Destroy(owner); }
            yield return null;
        }
    }
}
