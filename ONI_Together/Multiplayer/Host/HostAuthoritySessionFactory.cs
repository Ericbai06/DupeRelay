using System;

namespace ONI_Together.Multiplayer.Host
{
    public interface IHostAuthoritySessionFactory
    {
        HostAuthorityCoordinator Create(HostAuthoritySeed seed);
    }

    public sealed class HostAuthoritySessionFactory : IHostAuthoritySessionFactory
    {
        private readonly HostAuthorityConfiguration _configuration;
        private readonly HostAuthorityPorts _ports;

        public HostAuthoritySessionFactory(
            HostAuthorityConfiguration configuration,
            HostAuthorityPorts ports)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
        }

        public HostAuthorityCoordinator Create(HostAuthoritySeed seed)
            => new HostAuthorityCoordinator(
                _configuration, _ports, seed ?? throw new ArgumentNullException(nameof(seed)));
    }
}
