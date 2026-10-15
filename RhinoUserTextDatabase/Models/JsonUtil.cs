using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RhinoUserTextDatabase.Models
{
    /// <summary>
    /// JSON for the schema and view states stored in the document. Uses DataContractJsonSerializer,
    /// which ships with both .NET Framework 4.8 and .NET 7, so the plugin needs no extra DLLs.
    /// The output is plain JSON ({"Key":"...","IsVisible":true,...} and {"state":["key",...]}),
    /// compatible with what earlier versions wrote with System.Text.Json.
    /// </summary>
    public static class JsonUtil
    {
        private static DataContractJsonSerializerSettings Settings() =>
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true };

        public static string Serialize<T>(T value)
        {
            var serializer = new DataContractJsonSerializer(typeof(T), Settings());
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        public static T? Deserialize<T>(string json) where T : class
        {
            var serializer = new DataContractJsonSerializer(typeof(T), Settings());
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return serializer.ReadObject(stream) as T;
            }
        }
    }
}
