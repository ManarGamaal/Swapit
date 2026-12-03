namespace SwapIt.BLL.Common.Options
{
    public class UploadOptions
    {
        public const string SectionName = "Storage";

        public string Provider { get; set; } = "Local";
        public string RootPath { get; set; } = string.Empty;
        public string RequestPath { get; set; } = string.Empty;
        public string Bucket { get; set; } = string.Empty;
        public string Region { get; set; } = string.Empty;
        public string ServiceUrl { get; set; } = string.Empty;
        public string PublicBaseUrl { get; set; } = string.Empty;
        public string AccessKey { get; set; } = string.Empty;
        public string SecretKey { get; set; } = string.Empty;
        public bool ForcePathStyle { get; set; }
    }
}
