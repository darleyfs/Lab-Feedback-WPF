namespace Lab_Feedback_WPF.Services
{
    public interface IExtractionProgress
    {
        /// <summary>Called once, and only when there are zips. The token is cancelled when the grader cancels.</summary>
        CancellationToken Start(string folderName, int totalFiles);
        void Update(int current, string fileName);
        void Complete();
        void Fail(string message);
    }
}
