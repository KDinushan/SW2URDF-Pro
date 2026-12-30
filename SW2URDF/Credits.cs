/*
Part of SW2URDF Pro (MIT license). Copyright (c) 2026 Kaushika Dinushan.
*/

namespace SW2URDF
{
    // Shown in the SolidWorks add-in list, the export windows, every exported URDF and export_report.txt
    public static class Credits
    {
        public const string Product = "SW2URDF Pro";
        public const string DevelopedBy = "Developed and modified by Kaushika Dinushan";
        public const string BasedOn = "Based on SW2URDF 1.6.1 by Stephen Brawner";
        public const string AddInDescription = "SolidWorks to URDF exporter. " + DevelopedBy + ". " + BasedOn + ".";

        public static string Title(string title)
        {
            return title + " - " + Product + " " + Versioning.Version.GetCommitVersion() + ", by Kaushika Dinushan";
        }
    }
}
