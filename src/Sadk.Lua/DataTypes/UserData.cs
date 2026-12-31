using MoonSharp.Interpreter.Interop;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// An object of the host in a script's hands. Sadk.Lua fork: what a script may do with it is what its descriptor,
	/// written by hand, says; upstream's descriptors by reflection are not carried (FORK.md "Not carried").
	/// </summary>
	public class UserData : RefIdObject
	{
		private UserData()
		{
			// This type can only be instantiated using the Create method
		}

		/// <summary>
		/// The object behind the userdata.
		/// </summary>
		public object Object { get; private set; }

		/// <summary>
		/// The descriptor that answers the script's accesses.
		/// </summary>
		public IUserDataDescriptor Descriptor { get; private set; }

		/// <summary>
		/// A userdata value of an object with its descriptor.
		/// </summary>
		public static DynValue Create(object o, IUserDataDescriptor descr)
		{
			return DynValue.NewUserData(new UserData()
			{
				Descriptor = descr,
				Object = o
			});
		}
	}
}
