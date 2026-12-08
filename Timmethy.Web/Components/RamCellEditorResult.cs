namespace Timmethy.Web.Components;

/// <summary>
///     Result of the <see cref="RamCellEditor" /> (DialogResult.OK / Yes / Cancel in the desktop version).
/// </summary>
public enum RamCellEditorResult {
    /// <summary>Apply the entered Hi/Lo codes.</summary>
    Apply,

    /// <summary>Set the cell to 00 000.</summary>
    SetZero,

    Cancel
}
