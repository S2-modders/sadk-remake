using System;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// Enumeration (combinable as flags) of all the standard library modules
	/// </summary>
	[Flags]
	public enum CoreModules
	{
		/// <summary>
		/// Value used to specify no modules to be loaded (equals 0).
		/// </summary>
		None = 0,

		/// <summary>
		/// The basic methods. Includes "assert", "collectgarbage", "error", "print", "select", "type", "tonumber" and "tostring".
		/// </summary>
		Basic = 0x40,
		/// <summary>
		/// The global constants: "_G" and "_VERSION".
		/// </summary>
		GlobalConsts = 0x1,
		/// <summary>
		/// The table iterators: "next", "ipairs" and "pairs".
		/// </summary>
		TableIterators = 0x2,
		/// <summary>
		/// The metatable methods : "setmetatable", "getmetatable", "rawset", "rawget", "rawequal" and "rawlen".
		/// </summary>
		Metatables = 0x4,
		/// <summary>
		/// The string package
		/// </summary>
		String = 0x8,
		/// <summary>
		/// The table package 
		/// </summary>
		Table = 0x20,
		/// <summary>
		/// The error handling methods: "pcall" and "xpcall"
		/// </summary>
		ErrorHandling = 0x80,
		/// <summary>
		/// The math package
		/// </summary>
		Math = 0x100,
		/// <summary>
		/// The coroutine package
		/// </summary>
		Coroutine = 0x200,

		/// <summary>
		/// Every module.
		/// </summary>
		Preset_Complete = GlobalConsts | TableIterators | String | Table | Basic | Math | Metatables | ErrorHandling | Coroutine,
	}

	internal static class CoreModules_ExtensionMethods
	{
		public static bool Has(this CoreModules val, CoreModules flag)
		{
			return (val & flag) == flag;
		}
	}


}
