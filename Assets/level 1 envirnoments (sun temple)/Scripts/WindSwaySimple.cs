using System.Collections;
using System.Collections.Generic;
using UnityEngine;


namespace SunTemple{
	

	public class WindSwaySimple : MonoBehaviour {

		public float windIntensity = 3.0f;
		public float swayFrequency = 1.0f;
		public Vector3 direction = new Vector3 (1, 0, 1);
		private float seed;

		private Vector3 initialEulerAngles;

		// PERFORMANCE: only plants that are on screen sway, and plants farther than
		// 'fullRateDistance' from the camera update every 4th frame (you can't tell at that range).
		public float fullRateDistance = 40f;
		private Renderer[] renderers;
		private int frameOffset;
		private static Transform cam;
		private static int camFrame = -1;

		void Start () {
			seed = Random.Range (0.5f, 1.5f);	
			initialEulerAngles = transform.eulerAngles;
			renderers = GetComponentsInChildren<Renderer> ();
			frameOffset = Random.Range (0, 4);
		}

		bool Visible () {
			if (renderers == null || renderers.Length == 0) return true;
			for (int i = 0; i < renderers.Length; i++) if (renderers[i] != null && renderers[i].isVisible) return true;
			return false;
		}


		void Update () {
			if (!Visible ()) return;
			if (camFrame != Time.frameCount) { camFrame = Time.frameCount; Camera c = Camera.main; cam = c != null ? c.transform : null; }
			if (cam != null && (Time.frameCount + frameOffset) % 4 != 0 &&
			    (transform.position - cam.position).sqrMagnitude > fullRateDistance * fullRateDistance) return;

			float rotateFactor = Mathf.Sin (Time.time * seed * swayFrequency) * windIntensity;	

			Vector3 rot = new Vector3 (rotateFactor, initialEulerAngles.y, rotateFactor);

			transform.eulerAngles = rot;



			
		}
	}


}
