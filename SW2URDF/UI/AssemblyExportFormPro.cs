/*
Addition to SW2URDF (MIT license).
Developed by Kaushika Dinushan. Copyright (c) 2026 Kaushika Dinushan.

Additions to the two export pages:
- tick boxes on both trees, with buttons that change all ticked links or joints in one click
- "Reverse direction" for a joint axis
- changing the coordinate system, axis or type recalculates the joint at once
- closing the window with X does not lose the entered values
*/

using SolidWorks.Interop.swconst;
using SW2URDF.URDF;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SW2URDF.UI
{
    public partial class AssemblyExportForm : Form
    {
        private CheckBox reverseAxisCheckBox;
        private Label linkBulkLabel;
        private Label jointBulkLabel;
        private bool closeHandled;

        // Whose values the boxes show now. Only that link or joint may be saved from them.
        private Link linkInBoxes;
        private Joint jointInBoxes;

        // Windows selects another node every time a node is taken out of a tree. Those selections
        // are not clicks of the user, so they are ignored while the nodes move between the pages.
        private bool movingNodes;
        private LinkNode lastJointNode, lastLinkNode;

        // Called when the form loads, after Windows has scaled the designer controls.
        private void SetupProControls()
        {
            radioButtonCourse.Text = "Coarse";
            float scale = textBoxAxisX.Height / 20f;

            // Links page
            treeViewLinkProperties.CheckBoxes = true;
            linkBulkLabel = new Label();
            AddBulkPanel(treeViewLinkProperties, linkBulkLabel, scale, new[] {
                BulkButton("Tick all", (s, e) => TickAll(treeViewLinkProperties, true)),
                BulkButton("Tick none", (s, e) => TickAll(treeViewLinkProperties, false)),
                BulkButton("Mesh fine", (s, e) => SetTickedMeshDetail(true)),
                BulkButton("Mesh coarse", (s, e) => SetTickedMeshDetail(false)),
                BulkButton("Copy color + material", (s, e) => CopyAppearanceToTicked()),
            });
            treeViewLinkProperties.AfterCheck += (s, e) => UpdateBulkLabels();
            radioButtonFine.CheckedChanged += (s, e) => MeshDetailClicked();

            // Joints page
            treeViewJointTree.CheckBoxes = true;
            jointBulkLabel = new Label();
            AddBulkPanel(treeViewJointTree, jointBulkLabel, scale, new[] {
                BulkButton("Tick all", (s, e) => TickAll(treeViewJointTree, true)),
                BulkButton("Tick none", (s, e) => TickAll(treeViewJointTree, false)),
                BulkButton("Copy limits", (s, e) => CopyJointValuesToTicked(false)),
                BulkButton("Copy damping + friction", (s, e) => CopyJointValuesToTicked(true)),
            });
            treeViewJointTree.AfterCheck += (s, e) => UpdateBulkLabels();

            reverseAxisCheckBox = new CheckBox { Text = "Reverse direction", AutoSize = true };
            Controls.Add(reverseAxisCheckBox);
            reverseAxisCheckBox.Location = new Point(textBoxAxisZ.Left, textBoxAxisZ.Bottom + (int)(5 * scale));
            reverseAxisCheckBox.CheckedChanged += (s, e) => RecalculateSelectedJoint();

            comboBoxOrigin.SelectedIndexChanged += (s, e) => RecalculateSelectedJoint();
            comboBoxJointType.SelectedIndexChanged += (s, e) => RecalculateSelectedJoint();
            FormClosing += ProFormClosing;
            UpdateBulkLabels();
        }

        private void MoveJointsToBaseNode()
        {
            movingNodes = true;
            try
            {
                while (treeViewJointTree.Nodes.Count > 0)
                {
                    LinkNode node = (LinkNode)treeViewJointTree.Nodes[0];
                    treeViewJointTree.Nodes.Remove(node);
                    BaseNode.Nodes.Add(node);
                }
            }
            finally { movingNodes = false; }
        }

        private void FillJointPage()
        {
            movingNodes = true;
            try { FillJointTree(); }
            finally { movingNodes = false; }
        }

        private void ShowFirstJoint()
        {
            if (treeViewJointTree.Nodes.Count == 0) return;
            ShowNode(treeViewJointTree, lastJointNode ?? (LinkNode)treeViewJointTree.Nodes[0], TreeViewJointtreeAfterSelect);
        }

        // Selects a node and makes sure that the boxes show it, so a page never opens with empty or old values.
        private void ShowNode(TreeView tree, LinkNode node, TreeViewEventHandler afterSelect)
        {
            if (node == null || node.TreeView != tree) return;
            tree.SelectedNode = node;
            if (previouslySelectedNode != node) afterSelect(tree, new TreeViewEventArgs(node));
        }

        private static Button BulkButton(string text, EventHandler onClick)
        {
            Button b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 2, 4, 2),
                UseVisualStyleBackColor = true
            };
            b.Click += onClick;
            return b;
        }

        private static void AddBulkPanel(TreeView tree, Label label, float scale, Button[] buttons)
        {
            int height = (int)(56 * scale);
            FlowLayoutPanel panel = new FlowLayoutPanel { WrapContents = true };
            label.AutoSize = true;
            label.Margin = new Padding(0, 2, 0, 2);
            panel.Controls.Add(label);
            panel.SetFlowBreak(label, true);
            panel.Controls.AddRange(buttons);
            tree.Height -= height;
            panel.Bounds = new Rectangle(tree.Left, tree.Bottom + 2, tree.Width, height - 2);
            panel.Anchor = (tree.Anchor & ~AnchorStyles.Top) | AnchorStyles.Bottom;
            if ((tree.Anchor & AnchorStyles.Bottom) == 0)
            {
                panel.Anchor = tree.Anchor;
            }
            tree.Parent.Controls.Add(panel);
        }

        private static IEnumerable<LinkNode> AllNodes(TreeNodeCollection nodes)
        {
            foreach (LinkNode node in nodes)
            {
                yield return node;
                foreach (LinkNode child in AllNodes(node.Nodes)) yield return child;
            }
        }

        private static List<LinkNode> Ticked(TreeView tree)
        {
            return AllNodes(tree.Nodes).Where(n => n.Checked).ToList();
        }

        private void TickAll(TreeView tree, bool ticked)
        {
            foreach (LinkNode node in AllNodes(tree.Nodes)) node.Checked = ticked;
            UpdateBulkLabels();
        }

        private void UpdateBulkLabels()
        {
            if (linkBulkLabel == null) return;
            int links = Ticked(treeViewLinkProperties).Count, joints = Ticked(treeViewJointTree).Count;
            linkBulkLabel.Text = links == 0 ? "Tick links in the tree to change several at once"
                : "Change " + links + " ticked link" + (links == 1 ? "" : "s") + ":";
            jointBulkLabel.Text = joints == 0 ? "Tick joints in the tree to change several at once"
                : "Copy from the selected joint to " + joints + " ticked joint" + (joints == 1 ? "" : "s") + ":";
        }

        // True when something is ticked; otherwise tells the user what to do.
        private static bool SomethingTicked(TreeView tree, string what)
        {
            if (Ticked(tree).Count > 0) return true;
            MessageBox.Show("Tick one or more " + what + " in the tree first, or press \"Tick all\".", "Nothing ticked");
            return false;
        }

        private void SetTickedMeshDetail(bool fine)
        {
            if (!SomethingTicked(treeViewLinkProperties, "links")) return;
            LinkNode selected = treeViewLinkProperties.SelectedNode as LinkNode;
            foreach (LinkNode node in Ticked(treeViewLinkProperties)) node.Link.STLQualityFine = fine;
            if (selected != null)
            {
                bool selectedFine = selected.Link.STLQualityFine;
                radioButtonFine.Checked = selectedFine;
                radioButtonCourse.Checked = !selectedFine;
            }
            UpdateNodeText(BaseNode, false);
        }

        private void MeshDetailClicked()
        {
            if (AutoUpdatingForm || previouslySelectedNode == null || !panelLinkProperties.Visible) return;
            previouslySelectedNode.Link.STLQualityFine = radioButtonFine.Checked;
            UpdateNodeText(BaseNode, false);
        }

        private void CopyAppearanceToTicked()
        {
            LinkNode from = treeViewLinkProperties.SelectedNode as LinkNode;
            if (from == null)
            {
                MessageBox.Show("Select the link to copy from first (click its name).", "Nothing selected");
                return;
            }
            if (!SomethingTicked(treeViewLinkProperties, "links")) return;
            SaveLinkDataFromPropertyBoxes(from.Link);
            foreach (LinkNode node in Ticked(treeViewLinkProperties))
            {
                if (node != from) node.Link.Visual.Material.SetElement(from.Link.Visual.Material);
            }
        }

        private void CopyJointValuesToTicked(bool dynamics)
        {
            LinkNode from = treeViewJointTree.SelectedNode as LinkNode;
            if (from == null)
            {
                MessageBox.Show("Select the joint to copy from first (click its name).", "Nothing selected");
                return;
            }
            if (!SomethingTicked(treeViewJointTree, "joints")) return;
            SaveJointDataFromPropertyBoxes(from.Link.Joint);
            foreach (LinkNode node in Ticked(treeViewJointTree))
            {
                Joint to = node.Link.Joint;
                if (node == from || to.Type == "fixed") continue;
                if (dynamics)
                {
                    to.Dynamics.SetElement(from.Link.Joint.Dynamics);
                }
                else
                {
                    to.Limit.SetElement(from.Link.Joint.Limit);
                    to.Limit.SetRequired(to.Type == "revolute" || to.Type == "prismatic");
                }
            }
        }

        // The coordinate system, axis, type or direction of the selected joint was changed.
        private void RecalculateSelectedJoint()
        {
            LinkNode node = previouslySelectedNode;
            if (AutoUpdatingForm || node == null || panelLinkProperties.Visible || node.Link.Joint == null ||
                string.IsNullOrWhiteSpace(comboBoxOrigin.Text))
            {
                return;
            }
            try
            {
                SaveJointDataFromPropertyBoxes(node.Link.Joint);
                Link parent = ((node.Parent as LinkNode) ?? BaseNode).Link;
                Exporter.RefreshJoint(parent, node.Link, node.Nodes.Cast<LinkNode>().Select(n => n.Link));
            }
            catch (Exception ex)
            {
                logger.Error("Recalculating joint " + node.Link.Joint.Name + " failed", ex);
                MessageBox.Show("The joint could not be recalculated: " + ex.Message, "Joint " + node.Link.Joint.Name);
            }
            FillJointPropertyBoxes(node.Link.Joint);
        }

        private void SaveSelectedNode()
        {
            if (previouslySelectedNode == null) return;
            if (panelLinkProperties.Visible) SaveLinkDataFromPropertyBoxes(previouslySelectedNode.Link);
            else if (previouslySelectedNode.Link.Joint != null) SaveJointDataFromPropertyBoxes(previouslySelectedNode.Link.Joint);
        }

        private void SaveDocumentToDisk()
        {
            try
            {
                if (ActiveSWModel.GetSaveFlag())
                {
                    logger.Info("Saving assembly (export settings)");
                    ActiveSWModel.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, 0, 0);
                }
            }
            catch (Exception ex)
            {
                logger.Warn("Saving the assembly failed", ex);
            }
        }

        // Cancel button and the X of the window: offer to keep what was entered.
        private void ProFormClosing(object sender, FormClosingEventArgs e)
        {
            if (closeHandled) return;
            closeHandled = true;
            SaveSelectedNode();
            previouslySelectedNode = null;
            MoveJointsToBaseNode();
            SaveConfigTree(ActiveSWModel, BaseNode, true);
        }

        private void ShowExportResult(bool exportSTL)
        {
            string dir = Path.Combine(Exporter.SavePath, Exporter.PackageName);
            if (!Exporter.LastExportSucceeded) return;   // the exporter already showed why
            if (Exporter.ExportProblems.Count == 0)
            {
                MessageBox.Show("Export finished" + (exportSTL ? "" : " (URDF only, no meshes)") + ":\r\n" + dir, "URDF export");
            }
            else
            {
                MessageBox.Show("Export finished with problems:\r\n\r\n" + string.Join("\r\n", Exporter.ExportProblems) +
                    "\r\n\r\n" + dir, "URDF export", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
