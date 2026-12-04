namespace UBCodec.Tests.Util;

public class IntegrationTest
{
    protected static string _root = Path.GetFullPath("../../../../..");

    protected static string _artifacts = Path.Join(_root, "artifacts", "integration_test");
    
    [SetUp]
    public void SetUp()
    {
        if (Directory.Exists(_artifacts))
        {
            Directory.Delete(_artifacts, true);
        }
        
        Directory.CreateDirectory(_artifacts);
    }
}