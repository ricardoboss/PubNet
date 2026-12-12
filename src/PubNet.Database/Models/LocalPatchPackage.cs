using System.ComponentModel.DataAnnotations;

namespace PubNet.Database.Models;

// Presence is an explicit, verified link. It does not reserve the package name or set its owner.
public class LocalPatchPackage
{
	[Key]
	public string Name { get; set; } = null!;
}
