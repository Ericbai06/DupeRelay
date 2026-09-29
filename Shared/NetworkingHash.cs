using System;

namespace Shared
{
    public static class NetworkingHash
    {
        public static int ForConfigKey(string configKey)
        {
            if (configKey == null)
                return 0;

            unchecked
            {
                uint hash = 0;
                for (int i = 0; i < configKey.Length; i++)
                {
                    hash = char.ToLowerInvariant(configKey[i])
                        + (hash << 6)
                        + (hash << 16)
                        - hash;
                }

                return (int)hash;
            }
        }
    }
}
