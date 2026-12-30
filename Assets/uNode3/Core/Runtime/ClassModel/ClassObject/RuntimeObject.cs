using System;
using UnityEngine;

namespace MaxyGames.UNode {
	#region Base Classes
	[Serializable]
	public abstract class BaseRuntimeObject : IRuntimeClass, IRuntimeGenericFunction {
		public abstract string uniqueIdentifier { get; }

		public abstract object GetProperty(string Name);
		public abstract object GetVariable(string Name);

		public virtual T GetProperty<T>(string name) {
			var value = GetProperty(name);
			if(!object.ReferenceEquals(value, null)) {
				return (T)value;
			}
			return default;
		}
		public virtual T GetVariable<T>(string name) {
			var value = GetVariable(name);
			if(!object.ReferenceEquals(value, null)) {
				return (T)value;
			}
			return default;
		}

		public abstract object InvokeFunction(string Name, object[] values);
		public abstract object InvokeFunction(string Name, Type[] parameters, object[] values);

		public virtual object InvokeFunction(string name, Type[] genericArguments, Type[] parameters, object[] values) {
			throw new NotSupportedException($"Invoking generic function: {name} is not supported by runtime type: {GetType()}");
		}

		public abstract void SetProperty(string Name, object value);
		public abstract void SetProperty(string Name, object value, char @operator);

		public abstract void SetVariable(string Name, object value);
		public abstract void SetVariable(string Name, object value, char @operator);

		public override bool Equals(object other) {
			if(other is BaseRuntimeObject runtimeAsset) {
				return uNodeHelper.CompareRuntimeObject(this, runtimeAsset);
			}
			return base.Equals(other);
		}

		public override int GetHashCode() {
			return base.GetHashCode();
		}

		public static bool operator ==(BaseRuntimeObject x, BaseRuntimeObject y) {
			return uNodeHelper.CompareRuntimeObject(x, y);
		}

		public static bool operator !=(BaseRuntimeObject x, BaseRuntimeObject y) {
			return !uNodeHelper.CompareRuntimeObject(x, y);
		}
	}
	#endregion

	public abstract class RuntimeObject : BaseRuntimeObject {
		[NonSerialized]
		private string m_uniqueIdentifier;
		public override string uniqueIdentifier {
			get {
				if(m_uniqueIdentifier == null) {
					m_uniqueIdentifier = this.GetType().FullName;
				}
				return m_uniqueIdentifier;
			}
		}

		public virtual void OnAwake() { }

		public override void SetVariable(string name, object value) {
			uNodeHelper.RuntimeUtility.SetVariable(this, name, value);
		}

		public override void SetVariable(string name, object value, char @operator) {
			uNodeHelper.RuntimeUtility.SetVariable(this, name, value, @operator);
		}

		public override object GetVariable(string name) {
			return uNodeHelper.RuntimeUtility.GetVariable(this, name);
		}

		public override object GetProperty(string name) {
			return uNodeHelper.RuntimeUtility.GetProperty(this, name);
		}

		public override void SetProperty(string name, object value) {
			uNodeHelper.RuntimeUtility.SetProperty(this, name, value);
		}

		public override void SetProperty(string name, object value, char @operator) {
			uNodeHelper.RuntimeUtility.SetProperty(this, name, value, @operator);
		}

		public override object InvokeFunction(string name, object[] values) {
			return uNodeHelper.RuntimeUtility.InvokeFunction(this, name, values);
		}

		public override object InvokeFunction(string name, Type[] parameters, object[] values) {
			return uNodeHelper.RuntimeUtility.InvokeFunction(this, name, parameters, values);
		}

		public override object InvokeFunction(string name, Type[] genericArguments, Type[] parameters, object[] values) {
			return uNodeHelper.RuntimeUtility.InvokeFunction(this, name, genericArguments, parameters, values);
		}
	}
}