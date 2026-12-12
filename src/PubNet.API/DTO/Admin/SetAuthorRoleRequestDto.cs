using JetBrains.Annotations;
using System.ComponentModel.DataAnnotations;

namespace PubNet.API.DTO.Admin;

[PublicAPI]
public record SetAuthorRoleRequestDto([Required] bool? IsAdmin);
