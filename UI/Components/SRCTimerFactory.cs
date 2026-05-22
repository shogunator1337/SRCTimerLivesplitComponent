using LiveSplit.Model;
using LiveSplit.UI.Components;
using System;

[assembly: ComponentFactory(typeof(CollectorFactory))]

namespace LiveSplit.UI.Components
{
    public class CollectorFactory : IComponentFactory
    {
        public string ComponentName => "SRCTimer";

        public string Description => "Uploads your runs to the src backend";

        public ComponentCategory Category => ComponentCategory.Other;

        public IComponent Create(LiveSplitState state) => new CollectorComponent(state);

        public string UpdateName => ComponentName;

        public string UpdateURL => "";
        public string XMLURL => UpdateURL + "update.LiveSplit.SRCTimer.xml";

        public Version Version => Version.Parse("0.0.1");
    }
}