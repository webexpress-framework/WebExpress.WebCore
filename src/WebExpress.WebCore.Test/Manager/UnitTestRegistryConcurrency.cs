using WebExpress.WebCore.Test.Fixture;
using WebExpress.WebCore.WebInclude;
using WebExpress.WebCore.WebPage;

namespace WebExpress.WebCore.Test.Manager
{
    /// <summary>
    /// Tests that the registries announce what they remove and stay consistent when requests use
    /// them while they change.
    /// </summary>
    public class UnitTestRegistryConcurrency
    {
        /// <summary>
        /// Verifies that removing a plugin announces each of its pages. The removed pages were read
        /// after they had left the registry, so no page was disposed and no endpoint was told that
        /// its page was gone.
        /// </summary>
        [Fact]
        public void RemovingAPluginAnnouncesItsPages()
        {
            // arrange
            var componentHub = UnitTestFixture.CreateAndRegisterComponentHubMock();
            var plugin = componentHub.PluginManager.GetPlugin(typeof(TestPlugin));
            var pageManager = componentHub.PageManager as PageManager;
            var registered = componentHub.PageManager.Pages.Count();
            var removed = new List<IPageContext>();
            pageManager.RemovePage += (sender, e) => removed.Add(e);

            // act
            pageManager.Remove(plugin);

            // validation
            Assert.True(registered > 0);
            Assert.Equal(registered, removed.Count);
            Assert.Empty(componentHub.PageManager.Pages);
        }

        /// <summary>
        /// Verifies that removing a plugin announces each of its setting pages, so their routes are
        /// dropped, and takes the categories and groups along. The plugin's setting pages left the
        /// registry silently and its categories and groups stayed.
        /// </summary>
        [Fact]
        public void RemovingAPluginAnnouncesItsSettingPages()
        {
            // arrange
            var componentHub = UnitTestFixture.CreateAndRegisterComponentHubMock();
            var plugin = componentHub.PluginManager.GetPlugin(typeof(TestPlugin));
            var settingPageManager = componentHub.SettingPageManager as WebExpress.WebCore.WebSettingPage.SettingPageManager;
            var registered = componentHub.SettingPageManager.SettingPages.Count();
            var removed = new List<WebExpress.WebCore.WebSettingPage.ISettingPageContext>();
            settingPageManager.RemoveSettingPage += (sender, e) => removed.Add(e);

            // act
            settingPageManager.Remove(plugin);

            // validation
            Assert.True(registered > 0);
            Assert.Equal(registered, removed.Count);
            Assert.Empty(componentHub.SettingPageManager.SettingPages);
            Assert.Empty(componentHub.SettingPageManager.SettingCategories);
            Assert.Empty(componentHub.SettingPageManager.SettingGroups);
        }

        /// <summary>
        /// Verifies that removing a plugin announces each of its setting categories and groups.
        /// They left the registry without raising their remove events, so a listener kept the
        /// categories and groups of a plugin that was gone.
        /// </summary>
        [Fact]
        public void RemovingAPluginAnnouncesItsSettingCategoriesAndGroups()
        {
            // arrange
            var componentHub = UnitTestFixture.CreateAndRegisterComponentHubMock();
            var plugin = componentHub.PluginManager.GetPlugin(typeof(TestPlugin));
            var settingPageManager = componentHub.SettingPageManager as WebExpress.WebCore.WebSettingPage.SettingPageManager;
            var categories = componentHub.SettingPageManager.SettingCategories.Count();
            var groups = componentHub.SettingPageManager.SettingGroups.Count();
            var removedCategories = new List<WebExpress.WebCore.WebSettingPage.ISettingCategoryContext>();
            var removedGroups = new List<WebExpress.WebCore.WebSettingPage.ISettingGroupContext>();
            settingPageManager.RemoveSettingCategory += (sender, e) => removedCategories.Add(e);
            settingPageManager.RemoveSettingGroup += (sender, e) => removedGroups.Add(e);

            // act
            settingPageManager.Remove(plugin);

            // validation
            Assert.True(categories > 0);
            Assert.True(groups > 0);
            Assert.Equal(categories, removedCategories.Count);
            Assert.Equal(groups, removedGroups.Count);
        }

        /// <summary>
        /// Verifies that removing a plugin announces each of its includes and leaves none behind.
        /// </summary>
        [Fact]
        public void RemovingAPluginAnnouncesItsIncludes()
        {
            // arrange
            var componentHub = UnitTestFixture.CreateAndRegisterComponentHubMock();
            var plugin = componentHub.PluginManager.GetPlugin(typeof(TestPlugin));
            var includeManager = componentHub.IncludeManager as IncludeManager;
            var registered = componentHub.IncludeManager.Includes.Count();
            var removed = new List<IIncludeContext>();
            includeManager.RemoveInclude += (sender, e) => removed.Add(e);

            // act
            includeManager.Remove(plugin);

            // validation
            Assert.Equal(registered, removed.Count);
            Assert.Empty(componentHub.IncludeManager.Includes);
        }

        /// <summary>
        /// Verifies that requests creating the same task at the same time get one task. The plain
        /// dictionary threw on the second insert of an id, or was corrupted by concurrent writes.
        /// </summary>
        [Fact]
        public void ConcurrentTaskCreationYieldsOneTask()
        {
            // arrange
            var componentHub = UnitTestFixture.CreateAndRegisterComponentHubMock();
            var taskManager = componentHub.TaskManager;

            // act
            var tasks = Enumerable.Range(0, 64)
                .AsParallel()
                .WithDegreeOfParallelism(16)
                .Select(i => taskManager.CreateTask("Concurrent-" + (i % 4)))
                .ToList();

            // validation
            Assert.Equal(4, tasks.Distinct().Count());
            Assert.Same(taskManager.GetTask("concurrent-1"), taskManager.GetTask("CONCURRENT-1"));
        }

        /// <summary>
        /// Verifies that reading the page registry while a plugin is removed and registered again
        /// never throws.
        /// </summary>
        [Fact]
        public async Task ReadingPagesWhilePluginsChange()
        {
            // arrange
            var componentHub = UnitTestFixture.CreateAndRegisterComponentHubMock();
            var plugin = componentHub.PluginManager.GetPlugin(typeof(TestPlugin));
            var pageManager = componentHub.PageManager as PageManager;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            stop.CancelAfter(TimeSpan.FromSeconds(2));
            var register = typeof(PageManager).GetMethod("Register", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(WebExpress.WebCore.WebPlugin.IPluginContext)]);

            // act
            var reader = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    _ = componentHub.PageManager.Pages.Count();
                }
            }, TestContext.Current.CancellationToken);

            for (var i = 0; i < 50; i++)
            {
                pageManager.Remove(plugin);
                register.Invoke(pageManager, [plugin]);
            }

            stop.Cancel();

            // validation
            await reader.WaitAsync(TestContext.Current.CancellationToken);
            Assert.True(reader.IsCompletedSuccessfully);
        }
    }
}
