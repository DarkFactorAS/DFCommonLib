using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using DFCommonLib.Utils;
using DFCommonLib.Logger;
using DFCommonLib.Config;
using DFCommonLib.HttpApi;

namespace DFCommonLib.HttpApi.OAuth2
{
    public interface IServerOAuth2Provider
    {
        string PingServer();
        OAuth2AuthResponse Auth(OAuth2ClientData clientData);
        OAuth2CodeResponse Code(OAuth2CodeData codeData);
    }

    /// <summary>
    /// Shared, thread-safe cache of the oauth2 clients. Register as singleton so the
    /// cache outlives the transient provider.
    /// </summary>
    public class OAuth2ClientCache
    {
        public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);
        public static readonly TimeSpan UnknownClientReloadInterval = TimeSpan.FromSeconds(30);

        private readonly object _lock = new object();
        private readonly Func<DateTime> _utcNow;
        private IList<OAuth2ClientModel> _clients;
        private DateTime _lastLoadUtc = DateTime.MinValue;
        private DateTime _lastUnknownReloadUtc = DateTime.MinValue;

        public OAuth2ClientCache() : this(null) { }

        public OAuth2ClientCache(Func<DateTime> utcNow)
        {
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public IList<OAuth2ClientModel> Get(Func<IList<OAuth2ClientModel>> loader, IDFLogger<ServerOAuth2Provider> logger)
        {
            lock (_lock)
            {
                if (_clients == null || _utcNow() - _lastLoadUtc >= RefreshInterval)
                {
                    Load(loader, logger);
                }
                return _clients;
            }
        }

        /// <summary>Reload because an unknown client was seen; throttled.</summary>
        public IList<OAuth2ClientModel> ReloadForUnknownClient(Func<IList<OAuth2ClientModel>> loader, IDFLogger<ServerOAuth2Provider> logger)
        {
            lock (_lock)
            {
                var now = _utcNow();
                if (now - _lastUnknownReloadUtc >= UnknownClientReloadInterval)
                {
                    _lastUnknownReloadUtc = now;
                    Load(loader, logger);
                }
                return _clients;
            }
        }

        private void Load(Func<IList<OAuth2ClientModel>> loader, IDFLogger<ServerOAuth2Provider> logger)
        {
            try
            {
                var loaded = loader();
                _clients = loaded == null ? null : new List<OAuth2ClientModel>(loaded);
                _lastLoadUtc = _utcNow();
            }
            catch (Exception ex)
            {
                // keep old cache; retry on next request
                logger?.LogError($"Failed to reload oauth2 clients: {ex.Message}");
            }
        }
    }

    public class ServerOAuth2Provider : IServerOAuth2Provider
    {
        IDFLogger<ServerOAuth2Provider> _logger;
        OAuth2ClientCache _cache;
        IServerOAuth2Session _sessionProvider;
        IServerOAuth2Repository _serverOAuth2Repository;
        const int INVALID_CLIENT_ID = 1001;
        const int INVALID_CREDENTIALS = 1002;

        public ServerOAuth2Provider(
            IServerOAuth2Session sessionProvider,
            IServerOAuth2Repository serverOAuth2Repository,
            IDFLogger<ServerOAuth2Provider> logger)
            : this(sessionProvider, serverOAuth2Repository, logger, null)
        {
        }

        public ServerOAuth2Provider(
            IServerOAuth2Session sessionProvider,
            IServerOAuth2Repository serverOAuth2Repository,
            IDFLogger<ServerOAuth2Provider> logger,
            OAuth2ClientCache cache)
        {
            _logger = logger;
            _cache = cache ?? new OAuth2ClientCache();
            _sessionProvider = sessionProvider;
            _serverOAuth2Repository = serverOAuth2Repository;
        }

        private IList<OAuth2ClientModel> GetOAuth2Clients()
        {
            return _cache.Get(() => _serverOAuth2Repository.GetOAuth2Clients(), _logger);
        }

        public string PingServer()
        {
            _logger.LogInfo("PING-PONG");
            return "PONG";
        }

        public OAuth2AuthResponse Auth(OAuth2ClientData clientData)
        {
            if (clientData == null)
            {
                return ReturnAuthError(INVALID_CLIENT_ID, clientData?.ClientId);
            }

            var clients = GetOAuth2Clients();
            var client = clients?.FirstOrDefault(c => c.ClientId == clientData.ClientId);
            if (client == null)
            {
                // Unknown client: it may have been added recently, reload (throttled)
                clients = _cache.ReloadForUnknownClient(() => _serverOAuth2Repository.GetOAuth2Clients(), _logger);
                client = clients?.FirstOrDefault(c => c.ClientId == clientData.ClientId);
            }
            if (client == null)
            {
                return ReturnAuthError(INVALID_CLIENT_ID, clientData?.ClientId);
            }

            if (client.ClientSecret != clientData.ClientSecret)
            {
                // The secret may have been rotated: refresh (throttled) and re-check
                clients = _cache.ReloadForUnknownClient(() => _serverOAuth2Repository.GetOAuth2Clients(), _logger);
                client = clients?.FirstOrDefault(c => c.ClientId == clientData.ClientId);
                if (client == null)
                {
                    return ReturnAuthError(INVALID_CLIENT_ID, clientData?.ClientId);
                }
            }

            if (client.ClientSecret != clientData.ClientSecret)
            {
                return ReturnAuthError(INVALID_CREDENTIALS);
            }

            string code = Guid.NewGuid().ToString();

            _sessionProvider.RemoveSession();
            _sessionProvider.SetClientId(client.ClientId);
            _sessionProvider.SetCode(code);
            _sessionProvider.SetState(clientData.State);

            // TODO: Set minimum scope
            _sessionProvider.SetScope(client.Scope);

            return new OAuth2AuthResponse
            {
                Code = code,
                State = clientData.State,
            };
        }

        public OAuth2CodeResponse Code(OAuth2CodeData codeData)
        {
            var sessionClientId = _sessionProvider.GetClientId();
            if (string.IsNullOrEmpty(sessionClientId))
            {
                return ReturnOAuth2CodeError(INVALID_CREDENTIALS);
            }

            var sessionState = _sessionProvider.GetState();
            if (string.IsNullOrEmpty(sessionState))
            {
                return ReturnOAuth2CodeError(INVALID_CREDENTIALS);
            }

            if (codeData.State != sessionState)
            {
                return ReturnOAuth2CodeError(INVALID_CREDENTIALS);
            }

            var sessionCode = _sessionProvider.GetCode();
            if (string.IsNullOrEmpty(sessionCode))
            {
                return ReturnOAuth2CodeError(INVALID_CREDENTIALS);
            }

            if (sessionCode != codeData.Code)
            {
                return ReturnOAuth2CodeError(INVALID_CREDENTIALS);
            }

            var client = GetOAuth2Clients()?.FirstOrDefault(c => c.ClientId == sessionClientId);
            if (client == null)
            {
                return ReturnOAuth2CodeError(INVALID_CREDENTIALS);
            }

            //var sessionScope = _sessionProvider.GetScope();
            var jwtSecret = CreateString(32); // Generate a random secret for JWT signing

            string accessToken = GenerateJwtToken(jwtSecret, sessionClientId, client.TokenIssuer, client.TokenExpiresInSeconds);

            var responseCode = new OAuth2CodeResponse
            {
                AccessToken = accessToken,
                State = sessionState,
                TokenType = OAuth2Static.AuthenticationScheme,
                ExpiresIn = client.TokenExpiresInSeconds
            };

            _sessionProvider.SetCode(null); // Clear code after use
            _sessionProvider.SetToken(accessToken);
            _sessionProvider.SetServerSecret(jwtSecret);
            _sessionProvider.SetIssuer(client.TokenIssuer);

            return responseCode;
        }

        private OAuth2AuthResponse ReturnAuthError(int errorCode, string clientId = null)
        {
            _logger.LogWarning($"Auth Error: {errorCode}");
            return ReturnWebAPIError(new OAuth2AuthResponse(), errorCode, clientId) as OAuth2AuthResponse;
        }

        private OAuth2CodeResponse ReturnOAuth2CodeError(int errorCode)
        {
            _logger.LogWarning($"OAuth2 Code Error: {errorCode}");
            return ReturnWebAPIError(new OAuth2CodeResponse(), errorCode) as OAuth2CodeResponse;
        }

        private WebAPIData ReturnWebAPIError(WebAPIData returnObject, int errorCode, string clientId = null)
        {
            var sessionClientId = _sessionProvider.GetClientId();
            var message = GetErrorMessage(errorCode);
            var logMessage = message;
            if (errorCode == INVALID_CLIENT_ID)
            {
                // Quote the id so a blank id is visible; strip control chars to avoid log injection
                var safeId = new string((clientId ?? string.Empty).Where(ch => !char.IsControl(ch)).ToArray());
                logMessage = $"{message} '{safeId}'";
            }
            _logger.LogError("[ClientId:{0}] Error Code: {1}, Message: {2}", sessionClientId, errorCode, logMessage);

            returnObject.errorCode = errorCode;
            returnObject.message = message;

            return returnObject;
        }

        private string GetErrorMessage(int errorCode)
        {
            return errorCode switch
            {
                INVALID_CLIENT_ID => "Invalid client ID",
                INVALID_CREDENTIALS => "Invalid credentials",
                _ => "Unknown error"
            };
        }

        
        public string GenerateJwtToken(string secret, string audience, string issuer, uint expiresIn = 1)
        {
            // Enforce minimum secret length for security (e.g., 32 characters for HMAC-SHA256)
            if (string.IsNullOrEmpty(secret) || secret.Length < 32)
            {
                _logger.LogError("JWT secret is too short.");
                throw new ArgumentException("JWT secret is too short. It must be at least 32 characters long for adequate security.", nameof(secret));
            }
            var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
            var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
            var timeSpan = TimeSpan.FromSeconds(expiresIn);

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                //Subject = new System.Security.Claims.ClaimsIdentity(claims.Select(c => new System.Security.Claims.Claim(c.Key, c.Value))),
                Expires = DateTime.UtcNow.Add(timeSpan),
                SigningCredentials = credentials,
                Audience = audience,
                Issuer = issuer
            };

            var tokenHandler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
            var token = tokenHandler.CreateToken(tokenDescriptor);

            return tokenHandler.WriteToken(token);
        }

        private string CreateString(int stringLength)
        {
            const string allowedChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz0123456789!@$?_-";
            char[] chars = new char[stringLength];

            for (int i = 0; i < stringLength; i++)
            {
                chars[i] = allowedChars[RandomNumberGenerator.GetInt32(0, allowedChars.Length)];
            }

            return new string(chars);
        }
   }
}