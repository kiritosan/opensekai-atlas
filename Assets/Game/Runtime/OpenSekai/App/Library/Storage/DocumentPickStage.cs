using System.IO;

namespace OpenSekai.App.Library
{
    /// <summary>Where a pick of a file through the system's picker stands.</summary>
    internal enum DocumentPickStage
    {
        /// <summary>The system was asked for its picker, which may take seconds to come up.</summary>
        Opening,

        /// <summary>The picker is over the game.</summary>
        Choosing,

        /// <summary>A file was chosen and is being copied to where the game can read it.</summary>
        Reading
    }

    /// <summary>The system has no file picker, or did not open it; the message is for the player.</summary>
    internal sealed class DocumentPickerUnavailableException : IOException
    {
        internal DocumentPickerUnavailableException(string message) : base(message)
        {
        }
    }
}
