using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SunTemple
{
   

    public class Door : MonoBehaviour
    {
		public bool IsLocked = false;
        public bool DoorClosed = true;
        public float OpenRotationAmount = 90;
        public float RotationSpeed = 1f;
        private float MaxDistance = 5.0f;
		public string playerTag = "Player";
		[Tooltip("How close the player must be to use the door (m).")]
		public float InteractRange = 2.2f;
		[Tooltip("Show a message when the player walks up to this door while it is locked.")]
		public bool ShowLockedPrompt = false;
		public string LockedText = "The door is locked";
		private Collider DoorCollider;

		private GameObject Player;
		private Camera Cam;
		private CursorManager cursor;

        Vector3 StartRotation;
        float StartAngle = 0;
        float EndAngle = 0;
        float LerpTime = 1f;
        float CurrentLerpTime = 0;
        bool Rotating;


		private bool scriptIsEnabled = true;



        void Start(){
            StartRotation = transform.localEulerAngles ;
			DoorCollider = GetComponent<BoxCollider> ();

			if (!DoorCollider) {
				Debug.LogWarning (this.GetType ().Name + ".cs on " + gameObject.name + "door has no collider", gameObject);
				scriptIsEnabled = false;
				return;
			}

			Player = GameObject.FindGameObjectWithTag (playerTag);

			if (!Player) {
				Debug.LogWarning (this.GetType ().Name + ".cs on " + this.name + ", No object tagged with " + playerTag + " found in Scene", gameObject);
				scriptIsEnabled = false;
				return;
			}

			Cam = Camera.main;
			if (!Cam) {
				Debug.LogWarning (this.GetType ().Name + ", No objects tagged with MainCamera in Scene", gameObject);
				scriptIsEnabled = false;
			}
		
			cursor = CursorManager.instance;

			if (cursor != null) {
				cursor.SetCursorToDefault ();
			}

					
        }



		void Update()
		{
			if (scriptIsEnabled) {
				if (Rotating) {
					Rotate ();
				}

				// press E (interact) next to the door to open / close it
				if (!Rotating && PlayerNear ()) {
					if (IsLocked) {
						if (ShowLockedPrompt) {
							GamePrompt.Show (LockedText);
							if (GameInput.Down (KeyCode.E, Act.Interact)) GameAudio.Play ("door_locked", transform.position);
						}
					} else {
						GamePrompt.Show ("Press " + GameInput.Key (Act.Interact) + " to " + (DoorClosed ? "open" : "close") + " the door");
						if (GameInput.Down (KeyCode.E, Act.Interact)) {
							Activate ();
							GameAudio.Play ("door_open", transform.position);
						}
					}
				}


				if (cursor != null) {
					CursorHint ();
				}
			}

		} 




		// the player is standing at the door (same floor, within reach)
		bool PlayerNear(){
			if (Player == null || !Player.activeInHierarchy) {
				Player = GameObject.FindGameObjectWithTag (playerTag);
				if (Player == null) return false;
			}
			Vector3 p = Player.transform.position + Vector3.up;
			Bounds b = DoorCollider.bounds;
			if (p.y < b.min.y - 0.5f || p.y > b.max.y + 0.5f) return false;
			Vector3 c = b.ClosestPoint (p);
			c.y = p.y;
			return Vector3.Distance (c, p) <= InteractRange;
		}

		void TryToOpen(){


            if (Mathf.Abs(Vector3.Distance(transform.position, Player.transform.position)) <= MaxDistance){	

				Ray ray = Cam.ScreenPointToRay (new Vector3 (Screen.width / 2, Screen.height / 2, 0));
				RaycastHit hit;
											
				if (DoorCollider.Raycast(ray, out hit, MaxDistance)){					
					if (IsLocked == false){
						Activate ();
					}
				}
			}
		}



		void CursorHint(){
			if (Mathf.Abs(Vector3.Distance(transform.position, Player.transform.position)) <= MaxDistance){	
				Ray ray = Cam.ScreenPointToRay (new Vector3 (Screen.width / 2, Screen.height / 2, 0));
				RaycastHit hit;

				if (DoorCollider.Raycast (ray, out hit, MaxDistance)) {
					if (IsLocked == false) {
						cursor.SetCursorToDoor ();
					} else if (IsLocked == true) {
						cursor.SetCursorToLocked ();
					}					
				} else {
					cursor.SetCursorToDefault ();
				}
			}
		}




        public void Activate()
        {
            if (DoorClosed)
                Open();
            else
                Close();
        }



       



        void Rotate()
        {
            CurrentLerpTime += Time.deltaTime * RotationSpeed;
            if (CurrentLerpTime > LerpTime)
            {
                CurrentLerpTime = LerpTime;
            }

            float _Perc = CurrentLerpTime / LerpTime;

            float _Angle = CircularLerp.Clerp(StartAngle, EndAngle, _Perc);
            transform.localEulerAngles = new Vector3(transform.eulerAngles.x, _Angle, transform.eulerAngles.z);

			if (CurrentLerpTime == LerpTime) {
				Rotating = false;
				DoorCollider.enabled = true;
			}
              
           
        }



        void Open()
        {
			DoorCollider.enabled = false;
            DoorClosed = false;
            StartAngle = transform.localEulerAngles.y;
            EndAngle =  StartRotation.y + OpenRotationAmount;
            CurrentLerpTime = 0;
            Rotating = true;
        }



        void Close()
        {
			DoorCollider.enabled = false;
            DoorClosed = true;
            StartAngle = transform.localEulerAngles.y;
            EndAngle = transform.localEulerAngles.y - OpenRotationAmount;
            CurrentLerpTime = 0;
            Rotating = true;
        }

    }
}