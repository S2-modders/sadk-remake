namespace MoonSharp.Interpreter.Execution
{
	/// <summary>
	/// Sadk.Lua fork: a local variable a closure captured (FORK.md 8). The function that declares it and every closure
	/// that captured it hold the same cell, so an assignment through one is seen by all; the values themselves never
	/// change. A local nothing captured has no cell. The reference id is what <c>debug.upvalueid</c> gives.
	/// </summary>
	internal sealed class UpvalueCell : RefIdObject
	{
		public DynValue Value;

		public UpvalueCell(DynValue value)
		{
			Value = value;
		}
	}
}
