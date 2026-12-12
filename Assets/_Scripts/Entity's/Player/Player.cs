using System.Collections;
using System.Collections.Generic;
using Mirror;
using Popcron;
using Steamworks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
using Gizmos = Popcron.Gizmos;

public class Player : BaseEntity
{
    [Space]
    public float sensitivity = 10f;
    public float checkIncrement = 0.1f;
    public float reach = 4.5f;
    
    [HideInInspector]
    public Transform cam;
    private PlayerObjects objects;
    private Animator animator;
    [HideInInspector]
    public PlayerInventory inventory;
    
    private bool leftMouseDown;
    private bool rightMouseDown;
    private float stepDistance;
    private const float BreakCooldown = 0.2f;
    private const float placeDelay = 0.21f;
    private bool miningHeld;
    private BlockType miningTool;
    private Block miningTarget;
    private Vector3Int miningPosition;
    private float miningStartedAt;
    private float miningProgress;
    private float nextMiningTime;
    private static readonly Vector2[] MiningCrackPoints =
    {
        new(0.47f, 0.53f), new(0.36f, 0.64f),
        new(0.47f, 0.53f), new(0.63f, 0.48f),
        new(0.47f, 0.53f), new(0.42f, 0.37f),
        new(0.36f, 0.64f), new(0.28f, 0.81f),
        new(0.63f, 0.48f), new(0.76f, 0.57f),
        new(0.42f, 0.37f), new(0.53f, 0.25f),
        new(0.36f, 0.64f), new(0.18f, 0.60f),
        new(0.63f, 0.48f), new(0.72f, 0.29f),
        new(0.76f, 0.57f), new(0.89f, 0.54f),
        new(0.53f, 0.25f), new(0.50f, 0.12f),
        new(0.28f, 0.81f), new(0.36f, 0.91f),
        new(0.72f, 0.29f), new(0.84f, 0.20f)
    };
    private const float MiningCrackWidth = 0.024f;
    private Block serverMiningTarget;
    private Vector3Int serverMiningPosition;
    private double serverMiningReadyAt;
    private IEnumerator placeCoroutine;
    [HideInInspector]
    public bool f3KeyComboUsed;
    private Menu escapeMenu;
    [HideInInspector]
    public bool escapeMenuOpen;

    private MeshFilter[] meshFilters;
    private int blockLightLastFrame;
    private int skyLightLastFrame;
    
    [SyncVar] 
    public string PlayerName;
    [SyncVar]
    public ulong SteamId;
    
    private static readonly int Speed = Animator.StringToHash("speed");
    private static readonly int Sneaking = Animator.StringToHash("sneaking");
    private static readonly int DoZWrite = Shader.PropertyToID("_doZWrite");

    private bool networkStarted => NetworkClient.active;
    
    // INFO:
    // 530ms from jumping to landing on the ground
    // 400ms to jump up one block

    public override void Start()
    {
        base.Start();
        
        Cursor.lockState = CursorLockMode.Locked;
        objects = GetComponent<PlayerObjects>();
        cam = objects.cam;
        inventory = GetComponent<PlayerInventory>();
        direction = objects.moveDirection;
        animator = GetComponent<Animator>();
        if (!Application.isPlaying) return;
        
        meshFilters = GetComponentsInChildren<MeshFilter>();
        SetMeshLight(15,15);

        if (isLocalPlayer)
        {
            CmdSetPlayerServerData(SteamClient.Name, SteamClient.SteamId);
        }
        
        objects.playerName.text = PlayerName;
        objects.playerName2.text = PlayerName;
        GameManager.Instance.players.Add(this);

        if (!isLocalPlayer && networkStarted)
        {
            inventory.enabled = false;
            cam.gameObject.SetActive(false);
            foreach (var obj in GetComponentsInChildren<Transform>())
            {
                obj.gameObject.layer = LayerMask.NameToLayer("Default");
            }
            return;
        }

        if (SettingsManager.instance != null)
        {
            cam.GetComponent<Camera>().fieldOfView = SettingsManager.instance.fov;
        }

        GameManager.Instance.localPlayer = this;
        if (cam.GetComponent<AudioListener>() == null)
        {
            cam.gameObject.AddComponent<AudioListener>();
        }
        GameManager.Instance.playerSpawned = true;
        GameManager.Instance.StartCheckingForChunks();
        
        GameObject.Find("Rendering/Camera").SetActive(false);
        
        GameObject.Find("Rendering").transform.GetChild(2).gameObject.SetActive(false);
        this.ExecuteAfterFrames(1, () =>
        {
            GameObject.Find("Rendering").transform.GetChild(2).gameObject.SetActive(true);
        });

        escapeMenu = GameObject.Find("PlayerCanvas/Menus/EscapeMenu").GetComponent<Menu>();
    }

    public void SetMeshLight(int skyLight, int blockLight)
    {
        foreach (var meshFilter in meshFilters)
        {
            var orgMesh = meshFilter.mesh;
            var vertexCount = orgMesh.vertexCount;
            var lightArray = new Vector2[vertexCount];
            for (var i = 0; i < vertexCount; i++)
            {
                lightArray[i] = new Vector2(skyLight,blockLight);
            }

            var mesh = new Mesh
            {
                vertices = orgMesh.vertices,
                uv = orgMesh.uv,
                triangles = orgMesh.triangles
            };
            mesh.SetUVs(1,lightArray);
            meshFilter.mesh = mesh;
        }
    }

    // Name plate name
    [Command]
    public void CmdSetPlayerServerData(string name, ulong steamId)
    {
        PlayerName = name;
        SteamId = steamId;
        RpcUpdatePlayerNameText();
    }

    [ClientRpc]
    public void RpcUpdatePlayerNameText()
    {
        objects.playerName.text = PlayerName;
        objects.playerName2.text = PlayerName;
    }
    
    // Name plate hidden
    [Command]
    public void CmdSetPlayerNamePlateHide(bool hidden)
    {
        RpcUpdatePlayerNamePlateHidden(hidden);
    }

    [ClientRpc]
    public void RpcUpdatePlayerNamePlateHidden(bool hidden)
    {
        if (hidden)
        {
            objects.playerName2.gameObject.SetActive(false);
            objects.playerNameBackground.material.SetFloat(DoZWrite, 2);
        }
        else
        {
            objects.playerName2.gameObject.SetActive(true);
            objects.playerNameBackground.material.SetFloat(DoZWrite, 6);
        }
    }
    

    private void OnEnable()
    {
        Gizmos.CameraFilter += cam => cam.transform == this.cam;
    }

    public override void FixedUpdate()
    {
        var beforeMove = transform.position;
        base.FixedUpdate();

        if (!Application.isPlaying || (networkStarted && !isLocalPlayer) || world == null) return;
        if (!isGrounded || isFlying || inventory == null || inventory.isOpen || escapeMenuOpen)
        {
            stepDistance = 0f;
            return;
        }

        var movement = transform.position - beforeMove;
        movement.y = 0f;
        stepDistance += movement.magnitude;
        var stride = isCrouching ? 1.45f : isSprinting ? 1.9f : 1.6f;
        if (stepDistance < stride) return;

        stepDistance %= stride;
        var footPosition = transform.position - Vector3.up * 0.12f;
        var surface = world.GetBlock(footPosition);
        if (surface != null)
        {
            BlockAudio.Play(BlockAudio.Action.Step, surface.type, footPosition);
        }
    }

    private static float GetMiningDuration(BlockType type, BlockType tool)
    {
        switch (type)
        {
            case BlockType.Stone: return tool == BlockType.MiningPick ? 0.65f : 2.4f;
            case BlockType.Log:
            case BlockType.WoodenSlab: return tool == BlockType.ChoppingAxe ? 0.45f : 1.2f;
            case BlockType.Glass:
            case BlockType.Leaves: return 0.3f;
            default: return 0.55f;
        }
    }

    private void ClearMiningTarget()
    {
        if (miningTarget == null) return;

        miningTarget = null;
        miningProgress = 0;
        if (networkStarted) CmdCancelMining();
    }

    private void UpdateMining()
    {
        if (!miningHeld || !Input.GetMouseButton(0) || inventory.isOpen || escapeMenuOpen)
        {
            miningHeld = false;
            ClearMiningTarget();
            return;
        }
        if (Time.unscaledTime < nextMiningTime) return;

        var target = TargetedBlock(reach, out _);
        if (target == null)
        {
            ClearMiningTarget();
            return;
        }

        var position = target.section.dataRef.GetGlobalBlockCoords(target.position);
        position.y += target.section.yOffset;
        var selected = inventory.SelectedItem;
        var tool = PlayerInventory.IsTool(selected) ? selected : BlockType.Nothing;
        if (!ReferenceEquals(target, miningTarget) || position != miningPosition || tool != miningTool)
        {
            ClearMiningTarget();
            miningTarget = target;
            miningPosition = position;
            miningTool = tool;
            miningStartedAt = Time.unscaledTime;
            if (networkStarted) CmdBeginMining(position, target.type, tool);
            return;
        }

        var duration = GetMiningDuration(target.type, miningTool);
        miningProgress = Mathf.Clamp01((Time.unscaledTime - miningStartedAt) / duration);
        if (miningProgress < 1f) return;

        if (networkStarted)
        {
            CmdFinishMining(position);
        }
        else
        {
            var type = target.type;
            world.SetBlock(position, BlockType.Air);
            inventory.AddItem(type);
        }
        miningTarget = null;
        miningProgress = 0;
        nextMiningTime = Time.unscaledTime + BreakCooldown;
    }

    private Block GetReachableMiningBlock(Vector3Int position)
    {
        if (cam == null || world == null) return null;

        var bounds = new Bounds((Vector3)position + Vector3.one * 0.5f, Vector3.one);
        if (bounds.SqrDistance(cam.position) > reach * reach) return null;

        var block = world.GetBlock(position);
        return block != null && block.BlockData.generateCollider ? block : null;
    }

    [Command]
    private void CmdBeginMining(Vector3Int position, BlockType type, BlockType tool)
    {
        var block = GetReachableMiningBlock(position);
        serverMiningTarget = block != null && block.type == type ? block : null;
        serverMiningPosition = position;
        serverMiningReadyAt = Time.unscaledTimeAsDouble + GetMiningDuration(type, tool);
    }

    [Command]
    private void CmdCancelMining()
    {
        serverMiningTarget = null;
    }

    [Command]
    private void CmdFinishMining(Vector3Int position)
    {
        var target = serverMiningTarget;
        serverMiningTarget = null;
        if (target == null || position != serverMiningPosition ||
            Time.unscaledTimeAsDouble + 0.05 < serverMiningReadyAt ||
            !ReferenceEquals(target, GetReachableMiningBlock(position)) ||
            WorldServer.instance == null) return;

        var type = target.type;
        WorldServer.instance.ApplyBlockChange(position, BlockType.Air);
        TargetCollectMinedBlock(type);
    }

    [TargetRpc]
    private void TargetCollectMinedBlock(BlockType type)
    {
        inventory.AddItem(type);
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || miningTarget == null) return;

        var bar = new Rect(Screen.width * 0.5f - 32f, Screen.height * 0.5f + 18f, 64f, 5f);
        var previousColor = GUI.color;
        GUI.color = new Color(0.08f, 0.10f, 0.12f, 0.9f);
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.color = new Color(0.35f, 0.9f, 0.7f);
        GUI.DrawTexture(new Rect(bar.x + 1f, bar.y + 1f, (bar.width - 2f) * miningProgress, 3f), Texture2D.whiteTexture);
        GUI.color = previousColor;
        var toolLabel = miningTool == BlockType.MiningPick ? "Mining pick" :
            miningTool == BlockType.ChoppingAxe ? "Chopping axe" : "Hand";
        GUI.Label(new Rect(bar.x - 4f, bar.y + 6f, 125f, 24f), toolLabel);
    }

    private void DrawMiningCracks()
    {
        if (miningTarget == null || miningProgress <= 0f) return;

        float height = miningTarget.blockShape == BlockShapes.Slab ? 0.5f : 1f;
        var center = (Vector3)miningPosition + new Vector3(0.5f, height * 0.5f, 0.5f);
        var towardCamera = cam.position - center;
        var vertical = Vector3.up * height;

        DrawMiningFace(center, Vector3.right * Mathf.Sign(towardCamera.x), Vector3.forward, vertical, towardCamera.x, 0.5f);
        DrawMiningFace(center, Vector3.up * Mathf.Sign(towardCamera.y), Vector3.right, Vector3.forward, towardCamera.y, height * 0.5f);
        DrawMiningFace(center, Vector3.forward * Mathf.Sign(towardCamera.z), Vector3.right, vertical, towardCamera.z, 0.5f);
    }

    private void DrawMiningFace(Vector3 center, Vector3 normal, Vector3 horizontal, Vector3 vertical, float viewOffset, float halfExtent)
    {
        if (Mathf.Abs(viewOffset) <= halfExtent) return;

        var origin = center + normal * (halfExtent + 0.002f) - (horizontal + vertical) * 0.5f;
        float visibleSegments = miningProgress * (MiningCrackPoints.Length / 2);
        for (var index = 0; index < MiningCrackPoints.Length && index / 2 < visibleSegments; index += 2)
        {
            var start = MiningCrackPoints[index];
            var end = Vector2.Lerp(start, MiningCrackPoints[index + 1], visibleSegments - index / 2);
            var from = origin + horizontal * start.x + vertical * start.y;
            var to = origin + horizontal * end.x + vertical * end.y;
            var strokeStep = Vector3.Cross(normal, to - from).normalized * (MiningCrackWidth / 6f);
            for (var stroke = -3; stroke <= 3; stroke++)
            {
                var offset = strokeStep * stroke;
                Gizmos.Line(from + offset, to + offset, Color.black);
            }
        }
    }
    
    public bool PlaceBlock()
    {
        var type = inventory.SelectedItem;
        if (type != BlockType.Nothing && !PlayerInventory.IsTool(type))
        {
            var targetedBlock = TargetedBlock(reach, out var blockPos);
            if (targetedBlock != null)
            {
                // Check if the block is not in the player
                if (!IsPlayerStandingIn(blockPos))
                {
                    if (networkStarted)
                    {
                        NetworkClient.Send(new WorldServer.SetBlockMessage(blockPos, type));
                    }
                    else
                    {
                        world.SetBlock(blockPos, type);
                    }
                    inventory.RemoveHeldItem();
                    return true;
                }
                
            }
        }
        return false;
    }

    public bool IsPlayerStandingIn(Vector3 posU)
    {
        var pos = Vector3Int.FloorToInt(posU);
        var blockPoss = new List<Vector3Int>();

        var position = transform.position;
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x - entityWidth, position.y, position.z - entityWidth)));
        blockPoss.Add( Vector3Int.FloorToInt(new Vector3(position.x - entityWidth, position.y + 1, position.z - entityWidth)));
        
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x + entityWidth, position.y, position.z - entityWidth)));
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x + entityWidth, position.y + 1, position.z - entityWidth)));
        
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x - entityWidth, position.y, position.z + entityWidth)));
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x - entityWidth, position.y + 1, position.z + entityWidth)));
        
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x + entityWidth, position.y, position.z + entityWidth)));
        blockPoss.Add(Vector3Int.FloorToInt(new Vector3(position.x + entityWidth, position.y + 1, position.z + entityWidth)));
        
        return blockPoss.Contains(pos);
    }

    public Block TargetedBlock(float tReach,out Vector3Int lastGlobalPos)
    {
        lastGlobalPos = Vector3Int.zero;
        var step = checkIncrement;
        while (step < tReach)
        {
            var pos = cam.position + cam.forward * step;
            var block = world.GetBlock(pos);
            if (block == null) return null;
            if (BlockDataManager.blockTypeDataDictionary[(int)block.type].generateCollider)
            {
                return block;
            }

            // lastGlobalPos = Vector3Int.FloorToInt(pos + FindNormal(pos, lastGlobalPos));
            lastGlobalPos = Vector3Int.FloorToInt(pos);
            
            step += checkIncrement;
        }
        return null;
    }

    // I am a fucking genius, I just fully came up with this shit
    // Loop through all vector directions and return the one that has less then 90 degrees between the camera and the block
    public Vector3 FindNormal(Vector3 pos, Vector3 lastPos)
    {
        var directions = new Vector3Int[]
        {
            Vector3Int.forward,
            Vector3Int.back,
            Vector3Int.left,
            Vector3Int.right,
            Vector3Int.up,
            Vector3Int.down
        };
        
        var angle = Vector3.Angle(pos, lastPos);
        
        var normal = Vector3Int.zero;
        
        foreach (var dir in directions)
        {
            var angleToDir = Vector3.Angle(lastPos - pos, dir);
            if (angleToDir < angle)
            {
                normal = dir;
                angle = angleToDir;
            }
        }
        
        return normal;
    }

    public override void Move()
    {
        base.Move();
        DoBodyRotation();
    }

    private void DoBodyRotation()
    {
        if (!Application.isPlaying) return;
        
        // if we move forward or backwards, we want to rotate the body to face the direction we are moving
        if (vertical != 0 && objects.body.localRotation.eulerAngles.x != Vector3.SignedAngle(objects.body.forward, objects.moveDirection.forward, Vector3.up))
        {
            RotateBody(Vector3.SignedAngle(objects.body.forward, objects.moveDirection.forward, Vector3.up)*(Time.deltaTime*6));
        }
        
        // if we move to the left, we want to rotate the body 45 degrees to the left
        if (horizontal < 0 && objects.body.localRotation.eulerAngles.x != Vector3.SignedAngle(objects.body.forward, Vector3.Lerp(-objects.moveDirection.right,objects.moveDirection.forward,0.5f), Vector3.up))
        {
            RotateBody(Vector3.SignedAngle(objects.body.forward, Vector3.Lerp(-objects.moveDirection.right,objects.moveDirection.forward,0.46f), Vector3.up)*(Time.deltaTime*10));
        }
        
        // if we move to the right, we want to rotate the body 45 degrees to the right
        if (horizontal > 0 && objects.body.localRotation.eulerAngles.x != Vector3.SignedAngle(objects.body.forward, Vector3.Lerp(objects.moveDirection.right,objects.moveDirection.forward,0.5f), Vector3.up))
        {
            RotateBody(Vector3.SignedAngle(objects.body.forward, Vector3.Lerp(objects.moveDirection.right,objects.moveDirection.forward,0.46f), Vector3.up)*(Time.deltaTime*10));
        }
    }

    private void DoHeadRotation()
    {
        var headRotation = objects.head.localRotation;
        var verticalRotation = headRotation.eulerAngles.x;
        var horizontalRotation = headRotation.eulerAngles.y;

        verticalRotation += -mouseY*sensitivity;
        horizontalRotation += mouseX*sensitivity;

        verticalRotation = verticalRotation switch
        {
            > 89 and < 200 => 89,
            < 271 and > 200 => 271,
            _ => verticalRotation
        };

        // Right lock
        if (horizontalRotation > 50 && horizontalRotation < 200)
        {
            horizontalRotation = 50-10;
            objects.body.Rotate(Vector3.up, 10);
        }
        // Left lock
        else if (horizontalRotation < 310 && horizontalRotation > 200)
        {
            horizontalRotation = 310+10;
            objects.body.Rotate(Vector3.up, -10);
        }

        // verticalRotation = Mathf.Clamp(verticalRotation, -90f, 90f);
        headRotation = Quaternion.Euler(verticalRotation, horizontalRotation, 0f);
        objects.head.localRotation = headRotation;
        objects.cam.localRotation = headRotation;

        // body.Rotate(Vector3.up, mouseX);
        
        objects.moveDirection.localRotation = Quaternion.Euler(0, horizontalRotation, 0);
    }

    public override void Update()
    {
        base.Update();
        if (Application.isPlaying)
        {
            var blockLight = World.Instance.GetBlock(transform.position).GetBlockLight();
            var skyLight = World.Instance.GetBlock(transform.position).GetSkyLight();
            
            // Do mesh lighting
            if (blockLightLastFrame != blockLight || skyLightLastFrame != skyLight)
            {
                SetMeshLight(skyLight,blockLight);
            }
            blockLightLastFrame = blockLight;
            skyLightLastFrame = skyLight;   
            
            objects.playerName2.rectTransform.sizeDelta = objects.playerName.rectTransform.sizeDelta;
            objects.playerName2.rectTransform.anchoredPosition = objects.playerName.rectTransform.anchoredPosition;
        }

        
        if (!Application.isPlaying || !isLocalPlayer && networkStarted) return;
        GetPlayerInput();
        UpdateMining();
        DrawMiningCracks();
        var vel = new Vector3(velocity.x, 0, velocity.z);
        animator.SetFloat(Speed, (vel.magnitude/Time.fixedDeltaTime)/walkSpeed);
        if (!isFlying)
        {
            animator.SetBool(Sneaking, isCrouching);
        }
        DoHeadRotation();

        var targetedBlock = TargetedBlock(reach, out _);
        if (targetedBlock != null)
        {
            var blockPos = targetedBlock.section.dataRef.GetGlobalBlockCoords(targetedBlock.position);
            blockPos.y += targetedBlock.section.yOffset;
            Gizmos.Draw<CubeDrawer>(Color.black, false, blockPos+ new Vector3(0.5f,0.5f,0.5f),Quaternion.identity, Vector3.one*1.01f);
        }
    }

    // When the body is rotated, the head needs to be rotated as well to keep the head in the same position
    private void RotateBody(float bodyYawRotation)
    {
        objects.body.Rotate(objects.body.up, bodyYawRotation);

        var headRotation = objects.head.localRotation.eulerAngles;
        headRotation += new Vector3(0, -bodyYawRotation, 0);
        objects.head.localRotation = Quaternion.Euler(headRotation);
    }
    
    public IEnumerator PlaceLoop()
    {
        while (true)
        {
            if (!Input.GetMouseButton(1))
            {
                break;
            }
            if (PlaceBlock())
            {
                yield return new WaitForSeconds(placeDelay);
            } else
            {
                yield return new WaitForSeconds(0.05f);
            }
        }
    }

    public WorldServer.SavePlayerMessage SavePlayer()
    {
        return new WorldServer.SavePlayerMessage(transform.position, objects.body.rotation, objects.head.rotation, inventory.slots, SteamId);
    }
    
    [TargetRpc]
    public void RpcLoadPlayer(NetworkConnection target, WorldServer.SavePlayerMessage message)
    {
        target.identity.GetComponent<Player>().LoadPlayer(message);   
    }
    
    public void LoadPlayer(WorldServer.SavePlayerMessage message)
    {
        this.ExecuteAfterFrames(1, () =>
        {
            transform.position = message.position;
            objects.body.rotation = message.bodyRotation;
            objects.head.rotation = message.headRotation;
            for (var i = 0; i < inventory.slots.Length; i++)
            {
                var slot = inventory.slots[i];
                var saveSlot = message.inventory[i];
                inventory.slots[i] = new PlayerInventory.Slot(slot, saveSlot.type, saveSlot.count, saveSlot.index);
                inventory.SetSlotBlockType(i, saveSlot.type);
                inventory.slots[i].SetCount(saveSlot.count);
            }
            inventory.EnsureStarterTools();
        });
    }

    private void GetPlayerInput()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (inventory.isOpen)
            {
                inventory.CloseInventory();
            }
            else
            {
                escapeMenu.Toggle();
                escapeMenuOpen = escapeMenu.opened;

                if (escapeMenuOpen && (isServer || !NetworkClient.active) && !World.Instance.isSaving)
                {
                    World.Instance.SaveWorld();
                }
            }
        }
        
        if (inventory.isOpen || escapeMenuOpen)
        {
            horizontal = 0;
            vertical = 0;
            verticalMomentum = 0;
            mouseX = 0;
            mouseY = 0;
            
            isCrouching = false;
            jumpRequest = false;
            
            return;
        }
        
        horizontal = Input.GetAxis("Horizontal");
        vertical = Input.GetAxis("Vertical");


        mouseX = Input.GetAxis("Mouse X");
        mouseY = Input.GetAxis("Mouse Y");
        

        
        
        if (Input.GetButtonDown("Sprint"))
        {
            isSprinting = true;
        }

        if (Input.GetKeyDown(KeyCode.V))
        {
            isFlying = !isFlying;
            verticalMomentum = 0;
        }
        
        if (Input.GetMouseButtonDown(0))
        {
            var hitPlayer = Physics.Raycast(objects.cam.position, objects.cam.forward, out var ray, reach, LayerMask.GetMask("Default"))
                ? ray.transform.GetComponentInParent<Player>()
                : null;
            if (hitPlayer != null)
            {
                hitPlayer.CmdAddForce(ray.transform.position -transform.position + Vector3.up, 12);
            }
            else
            {
                miningHeld = true;
            }
        }

        if (Input.GetMouseButtonUp(1))
        {
            if (placeCoroutine != null)
            {
                StopCoroutine(placeCoroutine);
                placeCoroutine = null;
            }
        }
        if (Input.GetMouseButtonDown(1))
        {
            if (placeCoroutine == null)
            {
                placeCoroutine = PlaceLoop();
                StartCoroutine(placeCoroutine);
            }
        }
        

        if (Input.GetButtonDown("Crouch"))
        {
            isCrouching = true;
            if (!isFlying)
            {
                isSprinting = false;
            }
            CmdSetPlayerNamePlateHide(true);
        }
        
        if (Input.GetButtonUp("Crouch"))
        {
            isCrouching = false;
            CmdSetPlayerNamePlateHide(false);
        }

        if (Input.GetKeyDown(KeyCode.B))
        {
            if (Input.GetKey(KeyCode.F3))
            {
                foreach (var entity in FindObjectsOfType<BaseEntity>())
                {
                    entity.drawBounds = !entity.drawBounds;
                }
                f3KeyComboUsed = true;
            }
        }


        if (isFlying)
        {
            if (Input.GetButton("Jump"))
            {
                verticalMomentum = flySpeed;
                if (isCrouching)
                {
                    verticalMomentum = 0;
                }
            }
            else if (isCrouching)
            {
                verticalMomentum = -flySpeed;
            }
            else
            {
                verticalMomentum *= 0.9f;
            }
        }

        if(isGrounded)
        {
            if (Input.GetButton("Jump"))
            {
                jumpRequest = true;
            }
            if(Input.GetButtonDown("Jump"))
            {
                isWaitingOnJumpDelay = false;
                StopCoroutine(nameof(WaitOnJumpDelay));
            }
            if(Input.GetButtonUp("Jump"))
            {
                jumpRequest = false;
            }
        }
    }

    private void OnDestroy()
    {
        var game = GameManager.Instance;
        if (game == null) return;

        game.players.Remove(this);
        if (ReferenceEquals(game.localPlayer, this))
        {
            game.localPlayer = null;
            game.playerSpawned = false;
        }
    }
}
