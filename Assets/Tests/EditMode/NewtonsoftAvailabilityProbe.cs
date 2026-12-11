using Newtonsoft.Json;
using NUnit.Framework;

namespace RoboSim.Tests.EditMode
{
    /// <summary>MS0 probe (Q-16): confirms Newtonsoft.Json is usable in Tuanjie 1.10.4.</summary>
    public sealed class NewtonsoftAvailabilityProbe
    {
        private sealed class Dto
        {
            public int Value { get; set; }
        }

        [Test]
        public void NewtonsoftJson_RoundTrip_Works()
        {
            string json = JsonConvert.SerializeObject(new Dto { Value = 7 });
            Dto dto = JsonConvert.DeserializeObject<Dto>(json);
            Assert.That(dto, Is.Not.Null);
            Assert.That(dto.Value, Is.EqualTo(7));
        }
    }
}
