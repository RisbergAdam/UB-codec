using UBCodec.Core.Encoder;
using UBCodec.Core.Utils;

namespace UBCodec.Tests.Util;

public class LabeledCounterTest
{
    [Test]
    public void Test()
    {
        var bitsCounter = new BitsCounter();
        bitsCounter.Increment(1, new()
        {
            FrameIndex = 1,
        });
    }
}