using System.Linq;

namespace MoonSharp.Interpreter.Execution
{
	/// <summary>
	/// The scope of a closure (container of upvalues)
	/// </summary>
	internal class ClosureContext
	{
		/// <summary>
		/// Gets the symbols.
		/// </summary>
		public string[] Symbols { get; private set; }

		/// <summary>
		/// Sadk.Lua fork: the cells of the captured variables, one per symbol (upstream: a list of writable values).
		/// </summary>
		public UpvalueCell[] Cells { get; private set; }

		public int Count { get { return Cells.Length; } }

		internal ClosureContext(SymbolRef[] symbols, UpvalueCell[] cells)
		{
			Symbols = symbols.Select(s => s.i_Name).ToArray();
			Cells = cells;
		}

		internal ClosureContext()
		{
			Symbols = new string[0];
			Cells = new UpvalueCell[0];
		}

	}
}
