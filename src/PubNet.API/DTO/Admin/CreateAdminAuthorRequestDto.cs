using System.ComponentModel.DataAnnotations;

namespace PubNet.API.DTO.Admin;

public record CreateAdminAuthorRequestDto(
	[Required] string Username,
	[Required] string Name,
	[Required, EmailAddress] string Email,
	[Required, Url] string Website);
