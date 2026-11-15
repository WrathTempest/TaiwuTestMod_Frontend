using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Reflection;

namespace TaiwuTestMod_Frontend.Utils
{
    public class ConfigContractResolver : DefaultContractResolver
    {
        protected override JsonProperty CreateProperty(
            MemberInfo member,
            MemberSerialization memberSerialization)
        {
            JsonProperty property = base.CreateProperty(member, memberSerialization);

            if (member is PropertyInfo prop && !property.Writable)
            {
                Type type = prop.PropertyType;

                while (type != null)
                {
                    if (type.IsGenericType &&
                        type.GetGenericTypeDefinition().Name == "ConfigItem`2")
                    {
                        property.Ignored = true;
                        break;
                    }

                    type = type.BaseType;
                }
            }

            return property;
        }
    }
}
