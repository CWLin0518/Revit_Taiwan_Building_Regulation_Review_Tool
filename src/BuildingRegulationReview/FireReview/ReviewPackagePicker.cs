using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BuildingRegulationReview.RegionEditor;

namespace BuildingRegulationReview.FireReview
{
    /// <summary>
    /// 選擇檢討套件: the one way a panel item asks which package to work on (DESIGN.md §4).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three items now need this — 編輯器, 檢討 and 圖說製作 — and the three only differ in what they
    /// say, so the wording is the caller's and the behaviour is not: a package whose Area Plan the
    /// user deleted is left out and explained rather than listed under its PackageId, one package is
    /// taken without asking, and none at all is a message that names the step to run first.
    /// </para>
    /// <para>
    /// Must be called in Revit's API context: it reads the packages and their Area Plans.
    /// </para>
    /// </remarks>
    internal static class ReviewPackagePicker
    {
        /// <summary>
        /// Asks, and returns null when there is nothing to pick or the user cancelled — both of
        /// which the caller reports as <see cref="Result.Cancelled"/>, because neither is a failure.
        /// </summary>
        /// <param name="dialogTitle">The title of the message shown when the project has no package.</param>
        /// <param name="emptyMessage">
        /// What to do first when there is no package to offer. It names the step the caller actually
        /// needs, which is not the same for every item: 圖說製作 needs a completed 檢討 as well.
        /// </param>
        /// <param name="prompt">The question above the list (<see cref="PackagePickerMessages"/>).</param>
        /// <param name="accept">
        /// The button that opens what was picked. It names the window the caller is about to open,
        /// so each item passes its own (驗證清單 C-12).
        /// </param>
        internal static PackageChoice Choose(
            UIApplication application,
            Document document,
            string dialogTitle,
            string emptyMessage,
            string prompt,
            string accept)
        {
            var packages = FireReviewModel.AvailablePackages(document);
            var choices = packages.Choices;

            if (choices.Count == 0)
            {
                TaskDialog.Show(dialogTitle, PackagePickerMessages.WithNotice(emptyMessage, packages.HiddenNotice));
                return null;
            }

            if (choices.Count == 1) return choices[0];

            var picker = new PackagePickerWindow(choices, packages.HiddenNotice, prompt, accept);
            new WindowInteropHelper(picker).Owner = application.MainWindowHandle;
            return picker.ShowDialog() == true ? picker.Selected : null;
        }
    }
}
