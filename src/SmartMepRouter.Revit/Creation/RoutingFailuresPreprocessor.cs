using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace SmartMepRouter.Revit.Creation
{
    /// <summary>
    /// Failure preprocessor that dismisses benign warnings (such as system connectivity notices)
    /// during duct and fitting creation, while capturing diagnostic details on fatal errors (Phase 8).
    /// </summary>
    public class RoutingFailuresPreprocessor : IFailuresPreprocessor
    {
        public List<string> ErrorDescriptions { get; } = new List<string>();
        public List<string> DismissedWarnings { get; } = new List<string>();
        public List<ElementId> FailingElementIds { get; } = new List<ElementId>();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            IList<FailureMessageAccessor> failureMessages = failuresAccessor.GetFailureMessages();
            bool hasError = false;

            foreach (FailureMessageAccessor failure in failureMessages)
            {
                FailureSeverity severity = failure.GetSeverity();
                string description = failure.GetDescriptionText();

                if (severity == FailureSeverity.Warning)
                {
                    DismissedWarnings.Add(description);
                    failuresAccessor.DeleteWarning(failure);
                }
                else if (severity == FailureSeverity.Error || severity == FailureSeverity.DocumentCorruption)
                {
                    ErrorDescriptions.Add(description);
                    foreach (ElementId id in failure.GetFailingElementIds())
                    {
                        if (!FailingElementIds.Contains(id))
                        {
                            FailingElementIds.Add(id);
                        }
                    }

                    // Never auto-resolve errors: Revit's default resolution is usually "delete element",
                    // which would silently commit a broken, partially connected run. Roll back instead
                    // and report the failing elements so the user sees exactly what went wrong.
                    hasError = true;
                }
            }

            return hasError ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }
    }
}
