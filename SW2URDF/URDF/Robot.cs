using System;
using System.Runtime.Serialization;
using System.Xml;

namespace SW2URDF.URDF
{
    //The base URDF element, a robot
    [DataContract(IsReference = true, Namespace = "http://schemas.datacontract.org/2004/07/SW2URDF")]
    public class Robot : URDFElement
    {
        [DataMember]
        public Link BaseLink { get; private set; }

        [DataMember]
        private readonly URDFAttribute NameAttribute;

        public string Name
        {
            get => (string)NameAttribute.Value;
            set => NameAttribute.Value = value;
        }

        public Robot() : base("robot", true)
        {
            BaseLink = new Link(null);
            NameAttribute = new URDFAttribute("name", true, "");

            ChildElements.Add(BaseLink);
            Attributes.Add(NameAttribute);
        }

        public override void WriteURDF(XmlWriter writer)
        {
            writer.WriteStartDocument();
            string buildVersion = Versioning.Version.GetBuildVersion();
            string commitVersion = Versioning.Version.GetCommitVersion();

            writer.WriteComment(" This URDF was automatically created by SolidWorks to URDF Exporter! " +
                "Originally created by Stephen Brawner (brawner@gmail.com) \r\n" +
                "     " + Credits.Product + ": " + Credits.DevelopedBy + " \r\n" +
                string.Format("     Commit Version: {0}  Build Version: {1}\r\n", commitVersion, buildVersion) +
                "     For more information, please see http://wiki.ros.org/sw_urdf_exporter ");

            // Pro: same as URDFElement.WriteURDF, plus <closed_loop> tags before </robot>
            if (!AreRequiredFieldsSatisfied())
            {
                throw new Exception("The required fields of the element " + ElementName + " have not been satisfied");
            }
            writer.WriteStartElement(ElementName);
            foreach (URDFAttribute attribute in Attributes)
            {
                if (attribute.Value != null)
                {
                    attribute.WriteURDF(writer);
                }
            }
            foreach (URDFElement child in ChildElements)
            {
                if (child.ElementContainsData())
                {
                    child.WriteURDF(writer);
                }
            }
            if (ClosedLoops != null && ClosedLoops.Count > 0)
            {
                writer.WriteComment(" closed_loop: pivot points of closed linkages (four-bar). " +
                    "Standard URDF tools ignore this tag. ");
                System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
                foreach (URDFExport.ClosedLoopTag loop in ClosedLoops)
                {
                    writer.WriteStartElement("closed_loop");
                    writer.WriteAttributeString("name", loop.Name);
                    writer.WriteAttributeString("type", loop.Type);
                    if (loop.Type == "rod")
                    {
                        writer.WriteAttributeString("length", loop.Length.ToString("R", inv));
                    }
                    writer.WriteStartElement("point");
                    writer.WriteAttributeString("link", loop.LinkA);
                    writer.WriteAttributeString("xyz", string.Join(" ", Array.ConvertAll(loop.PointA, d => d.ToString("R", inv))));
                    writer.WriteEndElement();
                    writer.WriteStartElement("point");
                    writer.WriteAttributeString("link", loop.LinkB);
                    writer.WriteAttributeString("xyz", string.Join(" ", Array.ConvertAll(loop.PointB, d => d.ToString("R", inv))));
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }
            }
            writer.WriteEndElement();
            writer.WriteEndDocument();
            writer.Close();
        }

        // Pro: closed linkage loops, written as <closed_loop> tags
        public System.Collections.Generic.List<URDFExport.ClosedLoopTag> ClosedLoops;

        public void SetBaseLink(Link link)
        {
            BaseLink = link;
            ChildElements.Clear();
            ChildElements.Add(link);
        }

        internal string[] GetJointNames(bool includeFixed)
        {
            return BaseLink.GetJointNames(includeFixed);
        }
    }
}