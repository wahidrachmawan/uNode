using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using System.Collections;
using MaxyGames.UNode.Nodes;

namespace MaxyGames.UNode {
	public sealed class Function : BaseFunction, IAttributeSystem, IGenericParameterSystem, IIcon {
		/// <summary>
		/// The modifier of this function.
		/// </summary>
		[Tooltip("The modifier of this function.")]
		public FunctionModifier modifier = new FunctionModifier();
		/// <summary>
		/// The return type of this function.
		/// </summary>
		[Tooltip("The return type of this function.")]
		[Filter(OnlyGetType = true, UnityReference = false, VoidType = true), HideInInspector]
		public SerializedType returnType = typeof(void);

		/// <summary>
		/// The list of attribute on this function.
		/// </summary>
		[HideInInspector]
		public List<AttributeData> attributes = new List<AttributeData>();
		/// <summary>
		/// The list of generic parameter on this function.
		/// </summary>
		[HideInInspector]
		public GenericParameterData[] genericParameters = new GenericParameterData[0];

		List<AttributeData> IAttributeSystem.Attributes {
			get {
				return attributes;
			}
		}

		public IList<GenericParameterData> GenericParameters {
			get {
				return genericParameters;
			}
			set {
				genericParameters = value is GenericParameterData[] array ? array : value.ToArray();
				EnsureGenericParameterOwners();
			}
		}

		public void EnsureGenericParameterOwners() {
			if(genericParameters == null) {
				genericParameters = new GenericParameterData[0];
				return;
			}
			for(int i = 0; i < genericParameters.Length; i++) {
				if(genericParameters[i] != null && genericParameters[i].owner != this) {
					genericParameters[i].owner = this;
				}
			}
		}

		/// <summary>
		/// Get the display name including generic parameters (e.g. Identity&lt;T&gt;).
		/// </summary>
		public string GetDisplayNameWithGenericParameters() {
			if(genericParameters != null && genericParameters.Length > 0) {
				return name + "<" + string.Join(", ", genericParameters.Where(p => p != null).Select(p => p.name)) + ">";
			}
			return name;
		}

		public override bool AllowCoroutine() {
			if(returnType != null && returnType.isAssigned) {
				System.Type rType = returnType;
				return rType == typeof(IEnumerable) || rType == typeof(IEnumerator) || rType.HasImplementInterface(typeof(IEnumerator<>)) || rType.HasImplementInterface(typeof(IEnumerable<>));
			}
			return false;
		}

		#region Invokes
		/// <summary>
		/// Invoke this function.
		/// </summary>
		/// <returns></returns>
		public object Invoke(GraphInstance instance) {
			return Invoke(instance, null, null);
		}

		public object Invoke(GraphInstance instance, object[] parameter) {
			return Invoke(instance, null, parameter);
		}

		public object Invoke(GraphInstance instance, Type[] genericArguments, object[] parameter) {
			EnsureGenericParameterOwners();
			int genericCount = genericParameters.Length;
			if(genericCount > 0) {
				if(genericArguments == null || genericArguments.Length != genericCount) {
					throw new ArgumentException("Generic argument count mismatch for function: " + name);
				}
			}
			else if(genericArguments != null && genericArguments.Length > 0) {
				throw new ArgumentException("Function: " + name + " is not generic.");
			}
			//In case it is a virtual/override function
			if(instance.graph != graphContainer && (modifier.Virtual || modifier.Override || graphContainer.IsInterface())) {
				var pTypes = parameters.Select(p => p.Type).ToArray();
				var graph = instance.graph;
				Function function = null;
				while(function == null) {
					function = graph.GetFunction(name, genericCount, pTypes);
					if(function == null) {
						var inheritType = graph.GetGraphInheritType();
						if(inheritType is IRuntimeMemberWithRef runtime) {
							graph = runtime.GetReferenceValue() as IGraph;
							if(graph == null)
								throw null;
						}
						else {
							throw null;
						}
					}
				}
				return function.DoInvoke(instance, genericArguments, parameter);
			}
			return DoInvoke(instance, genericArguments, parameter);
		}

		/// <summary>
		/// Invoke this function.
		/// </summary>
		/// <param name="parameter"></param>
		/// <returns></returns>
		internal object DoInvoke(GraphInstance instance, object[] parameter) {
			return DoInvoke(instance, null, parameter);
		}

		internal object DoInvoke(GraphInstance instance, Type[] genericArguments, object[] parameter) {
			EnsureGenericParameterOwners();
			var outPort = Entry.exit;
			if (outPort.GetTargetFlow() == null) {
				if(returnType != typeof(void)) {
					throw new Exception("The output port of the Entry is not assigned.");
				}
				return null;
			}

			void InitializeParameterAndLocalVariable(Flow flow) {
				if(flow.graphRunner != null) {
					flow.graphRunner.genericArguments = genericArguments;
				}
				//Init local variable to initial value
				if(LocalVariables != null) {
					foreach(var data in LocalVariables) {
						if(data.resetOnEnter) {
							flow.SetLocalData(data, data.defaultValue);
						}
					}
				}
				if(parameter != null) {
					for(int i = 0; i < parameter.Length; i++) {
						if(parameters[i].Type.IsValueType && parameters[i].isByRef == false) {
							flow.SetLocalData(null, parameters[i], ReflectionUtils.ValuePassing(parameter[i]));
						}
						else {
							flow.SetLocalData(null, parameters[i], parameter[i]);
						}
						//parameters[i].value = parameter[i];
					}
					//Debug.Log($"Invoking function: {Name} with parameters:{string.Join(", ", parameter)}");
				}
			}

			Type rType = returnType;
			if(genericArguments != null && genericArguments.Length > 0) {
				rType = MemberDataUtility.SubstituteType(rType, genericArguments);
			}
			if(outPort.IsCoroutine()) {
				if(rType.HasImplementInterface(typeof(IEnumerator<>))) {
					var flow = new CoroutineGraphRunner(instance, Entry.enter);
					var iterator = flow.NewCoroutine();

					InitializeParameterAndLocalVariable(iterator);

					var method = typeof(IteratorUtilities).GetMemberCached(nameof(IteratorUtilities.WrapEnumerator)) as System.Reflection.MethodInfo;
					method = ReflectionUtils.MakeGenericMethod(method, rType.ElementType());
					return method.InvokeOptimized(null, iterator.GetIterator());
				}
				else if(rType.HasImplementInterface(typeof(IEnumerable<>))) {
					var flow = new CoroutineGraphRunner(instance, Entry.enter);
					var iterator = flow.NewCoroutine();

					InitializeParameterAndLocalVariable(iterator);

					var method = typeof(IteratorUtilities).GetMemberCached(nameof(IteratorUtilities.WrapEnumerable)) as System.Reflection.MethodInfo;
					method = ReflectionUtils.MakeGenericMethod(method, rType.ElementType());
					return method.InvokeOptimized(null, iterator.GetIterator());
				}
				else if(rType == typeof(IEnumerable)) {
					return new IteratorUtilities.IEnumarableWrapper() {
						instance = instance,
						port = Entry.enter,
						onInitialize = InitializeParameterAndLocalVariable,
					};
				}
				else if(rType == typeof(IEnumerator)) {
					var flow = new CoroutineGraphRunner(instance, Entry.enter);
					var iterator = flow.NewCoroutine();

					InitializeParameterAndLocalVariable(iterator);

					return iterator.GetIterator();
				}
				throw new NotSupportedException(rType.FullName);
			}
			else {
				var runner = new RegularGraphRunner(instance, Entry.enter);
				var flow = StaticObjectPool.Allocate<RegularFlow>();
				flow.Initialize(runner.port, runner);

				InitializeParameterAndLocalVariable(flow);

				flow.Run();

				if(HasRefOrOut) {
					if(parameter != null) {
						for(int i = 0; i < parameter.Length; i++) {
							parameter[i] = flow.GetLocalData(null, parameters[i]);
						}
					}
				}

				if(rType != null && rType != typeof(void)) {
					var js = flow.jumpStatement;
					StaticObjectPool.Free(flow);
					if(js == null || js.jumpType != JumpStatementType.Return) {
						throw new Exception("No return value in function:" + name);
					}
					else {
						return js.value;
					}
				}

				StaticObjectPool.Free(flow);
				return null;
			}
		}

		static class IteratorUtilities {
			public struct IEnumarableWrapper : IEnumerable {
				public GraphInstance instance;
				public FlowInput port;
				public Action<Flow> onInitialize;

				public IEnumerator GetEnumerator() {
					var flow = new CoroutineGraphRunner(instance, port).NewCoroutine();
					onInitialize(flow);
					return flow.GetIterator();
				}
			}

			public struct IEnumerableWrapper<T> : IEnumerable<T> {
				public IEnumerator<T> target;

				public IEnumerator<T> GetEnumerator() {
					return target;
				}

				IEnumerator IEnumerable.GetEnumerator() {
					return target;
				}
			}

			public struct IEnumeratorWrapper<T> : IEnumerator<T> {
				public IEnumerator target;

				public T Current => target.Current.ConvertTo<T>();
				object IEnumerator.Current => target.Current;

				public void Dispose() {

				}

				public bool MoveNext() {
					return target.MoveNext();
				}

				public void Reset() {
					target.Reset();
				}
			}

			public static IEnumerator<T> WrapEnumerator<T>(IEnumerator iterator) {
				return new IEnumeratorWrapper<T>() { target = iterator };
			}

			public static IEnumerable<T> WrapEnumerable<T>(IEnumerator iterator) {
				return new IEnumerableWrapper<T>() { target = WrapEnumerator<T>(iterator) };
			}
		}
		#endregion

		#region Create Delegates
		public Delegate GetDelegate(GraphInstance instance) {
			return instance.GetDelegate(this);
		}
		#endregion

		/// <summary>
		/// Get the generic parameter by name
		/// </summary>
		/// <param name="name"></param>
		/// <returns></returns>
		public GenericParameterData GetGenericParameter(string name) {
			EnsureGenericParameterOwners();
			for(int i = 0; i < genericParameters.Length; i++) {
				if(genericParameters[i] != null && genericParameters[i].name == name) {
					return genericParameters[i];
				}
			}
			return null;
			//throw new System.Exception(name + " GenericParameter not found");
		}

		/// <summary>
		/// Get the return type of this function.
		/// </summary>
		/// <returns></returns>
		public override System.Type ReturnType() {
			EnsureGenericParameterOwners();
			if(returnType != null && returnType.isAssigned) {
				return returnType;
			}
			return typeof(void);
		}

		[System.Runtime.Serialization.OnDeserialized]
		void Init() {
			if(modifier == null)
				modifier = new FunctionModifier();
		}

		Type IIcon.GetIcon() {
			return typeof(TypeIcons.MethodIcon);
		}

		#region Constructors
		public Function() { }

		public Function(string name, Type returnType = null, IEnumerable<ParameterData> parameters = null) {
			this.name = name;
			this.returnType = returnType ?? typeof(void);
			if(parameters != null)
				this.parameters = new List<ParameterData>(parameters);
		}
		#endregion
	}
}