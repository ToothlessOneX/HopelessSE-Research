using System;
using Sandbox.ModAPI;

namespace ProceduralSystemsV3
{
    internal static class WorldStorage
    {
        private const string LayoutKey = "ProceduralSystemsV3_Layout_v1";

        /// <summary>Returns false for corrupt/unsupported existing data; never overwrites it.</summary>
        public static bool TryLoad(out SystemLayout layout, out bool exists, out string reason)
        {
            layout = null;
            reason = null;
            string xml;
            exists = MyAPIGateway.Utilities.GetVariable(LayoutKey, out xml);
            if (!exists) return true;
            if (string.IsNullOrWhiteSpace(xml))
            {
                reason = "saved layout exists but is empty";
                return false;
            }

            try
            {
                layout = MyAPIGateway.Utilities.SerializeFromXML<SystemLayout>(xml);
                if (layout == null)
                {
                    reason = "saved layout could not be deserialized";
                    return false;
                }
                if (layout.FormatVersion != 1)
                {
                    reason = "layout version " + layout.FormatVersion + " is unsupported";
                    layout = null;
                    return false;
                }
                if (layout.Bodies == null || layout.Bodies.Count == 0)
                {
                    reason = "saved layout contains no bodies";
                    layout = null;
                    return false;
                }
                foreach (BodySpec body in layout.Bodies)
                {
                    if (body == null || string.IsNullOrWhiteSpace(body.GeneratorSubtype) ||
                        body.DiameterMetres <= 0f || float.IsNaN(body.DiameterMetres) ||
                        double.IsNaN(body.X) || double.IsNaN(body.Y) || double.IsNaN(body.Z))
                    {
                        reason = "saved layout contains an invalid body record";
                        layout = null;
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                reason = "saved layout could not be read (" + ex.GetType().Name + ")";
                layout = null;
                return false;
            }
        }

        public static void Save(SystemLayout layout)
        {
            if (layout == null) throw new ArgumentNullException("layout");
            string xml = MyAPIGateway.Utilities.SerializeToXML(layout);
            MyAPIGateway.Utilities.SetVariable(LayoutKey, xml);
        }
    }
}
